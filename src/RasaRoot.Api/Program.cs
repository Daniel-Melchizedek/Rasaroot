RasaRoot.Data.EnvFile.Load(Directory.GetCurrentDirectory());
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddCors(opts => opts.AddDefaultPolicy(p =>
    p.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader()));

// Config
builder.Services.Configure<RasaRoot.Data.RelateOptions>(builder.Configuration.GetSection("Relate"));
builder.Services.Configure<RasaRoot.Data.AzureOpenAIOptions>(builder.Configuration.GetSection("AzureOpenAI"));
builder.Services.PostConfigure<RasaRoot.Data.AzureOpenAIOptions>(opts =>
{
    var ep  = Environment.GetEnvironmentVariable("AZURE_OPENAI_ENDPOINT");
    var key = Environment.GetEnvironmentVariable("AZURE_OPENAI_API_KEY");
    var dep = Environment.GetEnvironmentVariable("AZURE_OPENAI_DEPLOYMENT_NAME");
    var emb = Environment.GetEnvironmentVariable("AZURE_OPENAI_EMBEDDING_DEPLOYMENT");
    if (!string.IsNullOrEmpty(ep))  opts.Endpoint = ep;
    if (!string.IsNullOrEmpty(key)) opts.ApiKey = key;
    if (!string.IsNullOrEmpty(dep)) opts.DeploymentName = dep;
    if (!string.IsNullOrEmpty(emb)) opts.EmbeddingDeploymentName = emb;
});

// Seed loader
builder.Services.AddSingleton<RasaRoot.Data.SeedLoader>();
builder.Services.AddHostedService<RasaRoot.Api.Services.SeedLoaderHostedService>();
builder.Services.AddSingleton<RasaRoot.Api.Services.IntentService>();
builder.Services.AddSingleton<RasaRoot.Api.Services.GraphService>();
builder.Services.AddSingleton<RasaRoot.Api.Services.ExplanationService>();

var app = builder.Build();
app.UseCors();
app.MapControllers();

// RELATE_PREVIEW enables experimental Relate features (optional).
// Valid values in v1.6.0: local-callables, ontology, mixed-label-syntax, coll-zip
// hybrid-search is NOT a valid flag in v1.6.0 — vector and full-text SEARCH are fused in C# instead.
var preview = Environment.GetEnvironmentVariable("RELATE_PREVIEW");
if (!string.IsNullOrEmpty(preview))
    app.Logger.LogInformation("RELATE_PREVIEW={Preview}", preview);

app.Logger.LogInformation("Hybrid search uses separate vector and full-text SEARCH queries with weighted reciprocal-rank fusion in C#.");

app.Run();
