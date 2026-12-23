using System.ComponentModel.DataAnnotations;

namespace SchoolLibrary.Data.Models
{
    /// <summary>
    /// A file a student handed in: the PDF or a photo (of work in a notebook). Seen only by the student, the
    /// course's teachers and administrators. The bytes are in the file storage.
    /// </summary>
    public class SubmissionFile
    {
        public const int MaxPdfs = 1;
        public const int MaxPhotos = 5;
        public const int MaxPerSubmission = MaxPdfs + MaxPhotos;
        public const int MaxSizeBytes = 10 * 1024 * 1024;
        public const int StorageKeyMaxLength = 200;
        public const int FileNameMaxLength = 255;
        public const int ContentTypeMaxLength = 50;

        public int Id { get; set; }

        public int SubmissionId { get; set; }
        public AssignmentSubmission Submission { get; set; } = null!;

        /// <summary>The place among the files, from 1 (the pages of a notebook are in order).</summary>
        public int Order { get; set; }

        /// <summary>The key the file is stored under, e.g. "submissions/{guid}.jpg".</summary>
        [Required]
        [MaxLength(StorageKeyMaxLength)]
        public string StorageKey { get; set; } = string.Empty;

        /// <summary>The original file name, without folders.</summary>
        [Required]
        [MaxLength(FileNameMaxLength)]
        public string FileName { get; set; } = string.Empty;

        /// <summary>application/pdf, image/png, image/jpeg or image/webp, detected from the bytes.</summary>
        [Required]
        [MaxLength(ContentTypeMaxLength)]
        public string ContentType { get; set; } = string.Empty;

        public long SizeBytes { get; set; }

        public DateTime UploadedOn { get; set; }
    }
}
