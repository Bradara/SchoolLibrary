using System.Text;

namespace SchoolLibrary.Services.Common;

/// <summary>Download names made from titles that people write.</summary>
public static class FileNames
{
    // Path.GetInvalidFileNameChars depends on the server's system; the file is saved on the user's one
    private static readonly HashSet<char> Invalid = ['/', '\\', ':', '*', '?', '"', '<', '>', '|', .. Path.GetInvalidFileNameChars()];

    /// <summary>
    /// The text as a file name without an extension: characters a file name cannot hold become spaces, spaces are
    /// collapsed, and it is at most <paramref name="maxLength"/> characters. Empty when nothing is left.
    /// </summary>
    public static string Clean(string? text, int maxLength)
    {
        var name = new StringBuilder();
        foreach (var c in (text ?? string.Empty).Trim())
        {
            if (!Invalid.Contains(c) && !char.IsControl(c) && !char.IsWhiteSpace(c))
            {
                name.Append(c);
            }
            else if (name.Length > 0 && name[^1] != ' ')
            {
                name.Append(' ');
            }
        }

        var clean = name.ToString().Trim().TrimEnd('.');
        return clean.Length > maxLength ? clean[..maxLength].TrimEnd() : clean;
    }
}
