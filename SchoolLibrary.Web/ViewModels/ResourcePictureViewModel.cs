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

    /// <summary>The resource and its picture now, filled by the controller (not posted back).</summary>
    [BindNever]
    public Resource? Resource { get; set; }

    [BindNever]
    public ItemThumb? Thumb { get; set; }

    /// <summary>Whether the site of the resource is one whose pictures may be taken.</summary>
    public bool CanLookUp => ResourcePictureSources.Handles(Resource?.Url);
}
