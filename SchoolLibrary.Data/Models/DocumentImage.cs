using System.ComponentModel.DataAnnotations;

namespace SchoolLibrary.Data.Models
{
    /// <summary>
    /// A picture put into a Markdown document written in the site's editor. The document refers to it by
    /// address (<c>![описание](/Resources/Image/{guid})</c>), so the picture belongs to the teacher who
    /// uploaded it, not to one document. Only the metadata lives in the database; the bytes are kept by the
    /// file storage under <see cref="StorageKey"/>.
    /// </summary>
    public class DocumentImage
    {
        public const int MaxSizeBytes = 2 * 1024 * 1024;
        public const int MaxPerUserPerDay = 100;
        public const int StorageKeyMaxLength = 200;
        public const int FileNameMaxLength = 255;
        public const int ContentTypeMaxLength = 50;

        public int Id { get; set; }

        /// <summary>The key the file is stored under, e.g. "documents/{guid}.png".</summary>
        [Required]
        [MaxLength(StorageKeyMaxLength)]
        public string StorageKey { get; set; } = string.Empty;

        /// <summary>The original file name, without folders.</summary>
        [Required]
        [MaxLength(FileNameMaxLength)]
        public string FileName { get; set; } = string.Empty;

        /// <summary>image/png, image/jpeg, image/gif or image/webp, detected from the bytes.</summary>
        [Required]
        [MaxLength(ContentTypeMaxLength)]
        public string ContentType { get; set; } = string.Empty;

        public long SizeBytes { get; set; }

        /// <summary>Who uploaded it; null after the profile is deleted (the documents stay, so do their pictures).</summary>
        public string? OwnerId { get; set; }
        public ApplicationUser? Owner { get; set; }

        public DateTime UploadedOn { get; set; }
    }
}
