using Azure;
using System.ClientModel;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Relate.Net;
using RasaRoot.Api.Services;
using RasaRoot.Data;

namespace RasaRoot.Api.Controllers;

[ApiController]
[Route("api/query")]
public sealed class QueryController : ControllerBase
{
    private static readonly JsonSerializerOptions StreamJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IntentService _intentService;
    private readonly GraphService _graphService;
    private readonly ExplanationService _explanationService;

    public QueryController(IntentService intentService, GraphService graphService, ExplanationService explanationService)
    {
        _intentService = intentService;
        _graphService = graphService;
        _explanationService = explanationService;
    }

    [HttpPost]
    [ProducesResponseType<QueryResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status502BadGateway)]
    public async Task<ActionResult<QueryResponse>> Query([FromBody] QueryRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Query))
            return BadRequest(new { error = "Query must not be empty." });

        try
        {
            QueryResponse response = await ExecuteQueryAsync(request, null, cancellationToken);
            return Ok(response);
        }
        catch (NoDishFamilyException ex)
        {
            return BadRequest(new { error = ex.Message });
        }
        catch (IntentExtractionException ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "Intent extraction failed.", detail = ex.Message });
        }
        catch (RequestFailedException ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "Azure OpenAI request failed.", detail = ex.Message });
        }
        catch (ClientResultException ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { error = "Azure OpenAI request failed.", detail = ex.Message });
        }
        catch (RelateException ex)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "Relate graph query failed.", detail = ex.Message });
        }
    }

    [HttpPost("stream")]
    [Produces("text/event-stream")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> QueryStream([FromBody] QueryRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Query))
            return BadRequest(new { error = "Query must not be empty." });

        Response.StatusCode = StatusCodes.Status200OK;
        Response.ContentType = "text/event-stream; charset=utf-8";
        Response.Headers.CacheControl = "no-cache, no-transform";
        Response.Headers["X-Accel-Buffering"] = "no";

        async ValueTask EmitAsync(QueryProgressEvent progress)
        {
            string json = JsonSerializer.Serialize(progress, StreamJsonOptions);
            await Response.WriteAsync($"data: {json}\n\n", cancellationToken);
            await Response.Body.FlushAsync(cancellationToken);
        }

        try
        {
            QueryResponse response = await ExecuteQueryAsync(request, EmitAsync, cancellationToken);
            await EmitAsync(new QueryProgressEvent(
                "complete", "complete", "The graph trace is complete.", Response: response));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The browser closed the stream; let in-flight API and graph work cancel.
        }
        catch (Exception ex)
        {
            QueryProgressEvent error = ToProgressError(ex);
            try
            {
                await EmitAsync(error);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // The client disconnected while the error event was being sent.
            }
        }

        return new EmptyResult();
    }

    private async Task<QueryResponse> ExecuteQueryAsync(
        QueryRequest request,
        Func<QueryProgressEvent, ValueTask>? reportProgress,
        CancellationToken cancellationToken)
    {
        async ValueTask ReportAsync(QueryProgressEvent progress)
        {
            if (reportProgress is not null)
                await reportProgress(progress);
        }

        await ReportAsync(new QueryProgressEvent("stage", "intent", "Reading the dish and preference clues."));
        QueryConstraints constraints = await _intentService.ExtractConstraintsAsync(
            request.Query!, request.History, cancellationToken);
        await ReportAsync(new QueryProgressEvent(
            "intent", "intent", $"Identified {constraints.DishFamily} and its requested clues.", Constraints: constraints));

        await ReportAsync(new QueryProgressEvent(
            "stage", "relationship-search", "Following dish-family relationships to individual menu listings."));
        List<CandidateResult> deterministic = await _graphService.FindVariantsByConstraintsAsync(constraints, cancellationToken);
        await ReportAsync(new QueryProgressEvent(
            "candidate-set", "relationship-search", $"Found {deterministic.Count} linked menu listings.", Candidates: deterministic));

        await ReportAsync(new QueryProgressEvent(
            "stage", "hybrid-search", "Searching menu descriptions, names, and local aliases."));
        List<CandidateResult> hybrid = await _graphService.FindCandidatesByHybridSearchAsync(
            constraints, request.Query!, cancellationToken);
        List<CandidateResult> merged = GraphService.MergeAndDeduplicate(deterministic, hybrid);
        await ReportAsync(new QueryProgressEvent(
            "candidate-set", "hybrid-search", $"Combined graph and search evidence for {merged.Count} candidates.", Candidates: merged));

        await ReportAsync(new QueryProgressEvent(
            "stage", "evidence", "Tracing each listing to its restaurant and linked evidence source."));
        var complete = new List<CandidateResult>(merged.Count);
        foreach (CandidateResult candidate in merged)
        {
            EvidencePath path = await _graphService.BuildEvidencePathAsync(
                constraints, candidate.VariantName, candidate.Path.MenuItemName, cancellationToken);
            CandidateResult traced = candidate with { Status = GraphService.AssignClaimStatus(path), Path = path };
            complete.Add(traced);
            await ReportAsync(new QueryProgressEvent(
                "evidence", "evidence", $"Traced {traced.Path.MenuItemName} to its linked evidence.", Candidate: traced));
        }

        await ReportAsync(new QueryProgressEvent(
            "stage", "explanation", "Preparing an explanation from the verified graph evidence."));
        string explanation = await _explanationService.GenerateExplanationAsync(constraints, complete, cancellationToken);
        string? clarification = ClarificationService.QuestionIfNeeded(constraints, complete);
        return new QueryResponse(constraints, complete, explanation, clarification);
    }

    private static QueryProgressEvent ToProgressError(Exception exception) => exception switch
    {
        NoDishFamilyException ex => new QueryProgressEvent("error", "intent", ex.Message, ErrorStatusCode: StatusCodes.Status400BadRequest),
        IntentExtractionException => new QueryProgressEvent("error", "intent-service", "Intent extraction failed.", ErrorStatusCode: StatusCodes.Status502BadGateway),
        RequestFailedException => new QueryProgressEvent("error", "explanation", "Azure OpenAI request failed.", ErrorStatusCode: StatusCodes.Status502BadGateway),
        ClientResultException => new QueryProgressEvent("error", "explanation", "Azure OpenAI request failed.", ErrorStatusCode: StatusCodes.Status502BadGateway),
        RelateException => new QueryProgressEvent("error", "evidence", "Relate graph query failed.", ErrorStatusCode: StatusCodes.Status503ServiceUnavailable),
        _ => new QueryProgressEvent("error", "query", "The query could not be completed.", ErrorStatusCode: StatusCodes.Status500InternalServerError)
    };
}
