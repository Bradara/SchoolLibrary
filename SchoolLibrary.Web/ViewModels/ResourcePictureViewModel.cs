using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using SchoolLibrary.Data.Models;
using SchoolLibrary.Services.Resources.Pictures;

namespace SchoolLibrary.ViewModels;

/// <summary>The page where a teacher chooses the picture on the card of a resource.</summary>
public class ResourcePictureViewModel
{
    [Display(Name = "Нова картинка")]
    public IFormFile? File { get; set; }

    /// <summary>Whether the file is a picture of the page of the resource, taken with the button on this page.</summary>
    public bool IsPageShot { get; set; }

    /// <summary>The resource and its picture now, filled by the controller (not posted back).</summary>
    [BindNever]
    public Resource? Resource { get; set; }

    [BindNever]
    public ItemThumb? Thumb { get; set; }

    /// <summary>Whether the site of the resource is one whose pictures may be taken.</summary>
    public bool CanLookUp => ResourcePictureSources.Handles(Resource?.Url);

    /// <summary>The page to photograph, or null when this resource has none that can be.</summary>
    public string? PageUrl => Resource == null ? null : ResourcePageShots.PageOf(Resource);
}
