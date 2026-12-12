namespace RasaRoot.Data;

/// <summary>
/// Loads KEY=VALUE lines from a .env file. Existing process environment variables win.
/// </summary>
public static class EnvFile
{
    public static void Load(string startDirectory)
    {
        string? path = Find(startDirectory);
        if (path is null)
            return;

        foreach (string raw in File.ReadAllLines(path))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            int split = line.IndexOf('=');
            if (split <= 0)
                continue;

            string key = line[..split].Trim();
            string value = line[(split + 1)..].Trim().Trim('"');
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(key)))
                Environment.SetEnvironmentVariable(key, value);
        }
    }

    private static string? Find(string startDirectory)
    {
        var dir = new DirectoryInfo(startDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, ".env");
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        return null;
    }
}
