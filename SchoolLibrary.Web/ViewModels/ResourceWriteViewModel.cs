using System.ComponentModel.DataAnnotations;
using SchoolLibrary.Services.Resources;

namespace SchoolLibrary.ViewModels;

/// <summary>
/// The form for writing a Markdown document in the site's editor. It has the same details as an upload
/// (title, author, license, subjects, …), with the text in place of the file.
/// </summary>
public class ResourceWriteViewModel : ResourceUploadViewModel
{
    [Required(ErrorMessage = "Документът е празен.")]
    [MaxLength(MarkdownDocument.MaxLength, ErrorMessage = "Документът е по-дълъг от 200 000 знака.")]
    [Display(Name = "Текст")]
    public string Content { get; set; } = string.Empty;
}
