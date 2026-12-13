using VSProcedureHelper.Core.Parsing;

namespace VSProcedureHelper.Core;

public static class SqlWorkspaceScanner
{
    private static readonly string[] MarkerFiles = [".git", ".sln", ".slnx", ".sqlproj"];

    public static string FindRepositoryRoot(string activeFilePath)
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(activeFilePath) ?? activeFilePath);
        var fallback = dir.FullName;

        while (dir is not null)
        {
            if (MarkerFiles.Any(m =>
                    Directory.Exists(Path.Combine(dir.FullName, m)) ||
                    Directory.EnumerateFiles(dir.FullName, $"*{m}").Any()))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return fallback;
    }

    public static IReadOnlyList<SqlSourceInput> LoadAllSqlFiles(string activeFilePath, string activeFileText)
    {
        var root = FindRepositoryRoot(activeFilePath);
        var normalizedActive = Path.GetFullPath(activeFilePath);
        var results = new List<SqlSourceInput>
        {
            new(activeFileText, normalizedActive)
        };

        foreach (var file in Directory.EnumerateFiles(root, "*.sql", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
                file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var fullPath = Path.GetFullPath(file);
            if (string.Equals(fullPath, normalizedActive, StringComparison.OrdinalIgnoreCase))
            {
                continue; // Använd redan inläst buffertext för den aktiva filen
            }

            results.Add(new SqlSourceInput(File.ReadAllText(fullPath), fullPath));
        }

        return results;
    }
}