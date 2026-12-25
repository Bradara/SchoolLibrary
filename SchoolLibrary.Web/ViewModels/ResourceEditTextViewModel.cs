using System.ComponentModel.DataAnnotations;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.ViewModels;

/// <summary>Editing the text of a Markdown document in the site's editor (the other details stay).</summary>
public class ResourceEditTextViewModel
{
    public int Id { get; set; }

    /// <summary>Shown in the heading; filled by the controller, never taken from the form.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>The beginning of the document drawn by the browser, as in <see cref="ResourceUploadViewModel.Cover"/>.</summary>
    public IFormFile? Cover { get; set; }

    [Required(ErrorMessage = "Документът е празен.")]
    [MaxLength(MarkdownDocument.MaxLength, ErrorMessage = "Документът е по-дълъг от 200 000 знака.")]
    [Display(Name = "Текст")]
    public string Content { get; set; } = string.Empty;
}
