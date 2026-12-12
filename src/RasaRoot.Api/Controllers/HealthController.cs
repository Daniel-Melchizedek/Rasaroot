using Microsoft.AspNetCore.Mvc;
using Relate.Net;

namespace RasaRoot.Api.Controllers;

[ApiController]
[Route("[controller]")]
public class HealthController : ControllerBase
{
    [HttpGet]
    public IActionResult Get()
    {
        using var db = RelateDatabase.OpenInMemory();
        using var conn = db.Connect();
        var version = conn.Query(
            "CALL dbms.components() YIELD name, versions WHERE name = 'Relate' RETURN versions[0] AS version")
            .Scalar<string>();
        return Ok(new { relate = version });
    }
}
