namespace SchoolLibrary.Services.Markdown.Graphs;

/// <summary>A graph block or a formula in it cannot be read. The message is shown to the reader.</summary>
public class GraphException : Exception
{
    public GraphException(string message)
        : base(message)
    {
    }
}
