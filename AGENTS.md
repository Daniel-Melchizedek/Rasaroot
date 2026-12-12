## relate

relate, the embedded Cypher graph database (relatedb.ai).

- Install CLI on Windows: `powershell -ExecutionPolicy ByPass -c "irm https://relatedb.ai/install.ps1 | iex"`
- Check: `relate --version`
- Query: `relate --database ./data/rasaroot.rl --read-only --mode envelope "MATCH (n) RETURN count(n) AS n"`
- Pass values as `$parameters` with `--param name=<value>`, never by pasting them into the statement.
- Open stores with `--read-only` until you are asked to write.
- Exit codes: 0 success, 1 runtime failure, 2 usage error, 5 conflict or locked store, 6 rejected statement, 7 timeout.
- MCP, read-only: `relate serve --mcp stdio --database ./data/rasaroot.rl --read-only`
- Command reference for the installed version: `relate agent-context`
- Docs index: https://relatedb.ai/docs/llms.txt

## RasaRoot Setup

1. Clone: `git clone <repo>`
2. Set env vars from `.env.example` → copy to `.env` and fill in values
3. Set `RelateNativeLibraryPath=<abs path to relate-ffi/relate_ffi.dll>`
4. (Optional) Set `RELATE_PREVIEW=ontology` to enable graph type inspection features
5. Run the API: `dotnet run --project src/RasaRoot.Api` (http://localhost:5001)
6. Run the UI in another terminal: `dotnet run --project src/RasaRoot.Web` (http://localhost:5204)
7. The seed loader auto-creates `data/rasaroot.rl` on first run
8. Health check: `GET http://localhost:5001/health`
