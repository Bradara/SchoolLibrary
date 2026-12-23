namespace SchoolLibrary.Tests;

/// <summary>Finds files of the solution that tests read (found by walking up from the test output folder).</summary>
internal static class TestFiles
{
    public static string BootstrapIconsCss() =>
        Find(Path.Combine("SchoolLibrary.Web", "wwwroot", "lib", "bootstrap-icons", "bootstrap-icons.min.css"));

    /// <summary>The folder with the source of the services project.</summary>
    public static string ServicesSource() =>
        Path.GetDirectoryName(Find(Path.Combine("SchoolLibrary.Services", "SchoolLibrary.Services.csproj")))!;

    private static string Find(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("A file of the solution was not found.", relative);
    }
}
