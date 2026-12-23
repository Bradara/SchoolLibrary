using Microsoft.AspNetCore.Mvc.ModelBinding;
using SchoolLibrary.Data.Enums;
using SchoolLibrary.Data.Models;
using System.ComponentModel.DataAnnotations;

namespace SchoolLibrary.ViewModels;

// Shared by Create and Edit: resource fields plus the checkbox selections
public class ResourceFormViewModel
{
    public int Id { get; set; }

    [Required(ErrorMessage = "Заглавието е задължително")]
    [MaxLength(100, ErrorMessage = "Заглавието не може да бъде по-дълго от 100 символа")]
    [Display(Name = "Заглавие")]
    public string Title { get; set; } = string.Empty;

    [Required(ErrorMessage = "Посочете автора на материала.")]
    [MaxLength(100, ErrorMessage = "Авторът не може да бъде по-дълъг от 100 символа")]
    [Display(Name = "Автор")]
    public string Author { get; set; } = string.Empty;

    [MaxLength(100, ErrorMessage = "Източникът не може да бъде по-дълъг от 100 символа")]
    [Display(Name = "Източник")]
    public string? Source { get; set; }

    [MaxLength(1000, ErrorMessage = "Описанието не може да бъде по-дълго от 1000 символа")]
    [Display(Name = "Описание")]
    public string? Description { get; set; }

    [Required(ErrorMessage = "Уеб адресът е задължителен")]
    [MaxLength(500, ErrorMessage = "Уеб адресът не може да бъде по-дълъг от 500 символа")]
    [Display(Name = "Уеб адрес")]
    public string Url { get; set; } = string.Empty;

    [Display(Name = "Вид")]
    public ResourceKind Kind { get; set; } = ResourceKind.Lesson;

    // The ticked audience groups. The form always posts a hidden "None" as well, so an empty selection
    // ("only me") is told apart from a form that did not send the field at all (which keeps everyone).
    [Display(Name = "Видимост")]
    public List<ResourceAudience> Audience { get; set; } = new()
    {
        ResourceAudience.Guests, ResourceAudience.Students, ResourceAudience.Parents, ResourceAudience.Teachers
    };

    [Required(ErrorMessage = "Изберете лиценз")]
    [Display(Name = "Лиценз")]
    public int? LicenseId { get; set; }

    // Ids of the ticked checkboxes
    [Display(Name = "Предмети")]
    public List<int> SelectedCategoryIds { get; set; } = new();

    [Display(Name = "Класове")]
    public List<int> SelectedGradeLevelIds { get; set; } = new();

    // The file of an uploaded resource (Kind = Upload), shown instead of the link; filled by the controller,
    // never taken from the form
    [BindNever]
    public string? FileName { get; set; }

    [BindNever]
    public long FileSizeBytes { get; set; }

    public bool IsUpload => Kind == ResourceKind.Upload;

    /// <summary>Editing a course's own resource: the course decides who sees it, so there is no audience picker.</summary>
    [BindNever]
    public bool InCourse { get; set; }

    // Set by the controller when the link is already in the library, to offer a link to that resource
    public int? DuplicateOfId { get; set; }

    /// <summary>Only when creating: the course topic the resource is made in (checked again by the service).</summary>
    public int? CourseTopicId { get; set; }

    /// <summary>The course and topic for the notice on the form, filled by the controller (not posted back).</summary>
    [Microsoft.AspNetCore.Mvc.ModelBinding.BindNever]
    public SchoolLibrary.Services.Courses.CourseTopicPlacement? Placement { get; set; }

    // All available options, filled by the controller (not posted back)
    public List<Category> AllCategories { get; set; } = new();
    public List<GradeLevel> AllGradeLevels { get; set; } = new();
    public List<License> AllLicenses { get; set; } = new();
}
