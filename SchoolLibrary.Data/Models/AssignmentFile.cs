using System.ComponentModel.DataAnnotations;

namespace SchoolLibrary.Data.Models
{
    /// <summary>A PDF the teacher attached to an assignment. The bytes are in the file storage.</summary>
    public class AssignmentFile
    {
        public const int MaxPerAssignment = 3;
        public const int MaxSizeBytes = 10 * 1024 * 1024;
        public const int StorageKeyMaxLength = 200;
        public const int FileNameMaxLength = 255;

        public int Id { get; set; }

        public int AssignmentId { get; set; }
        public Assignment Assignment { get; set; } = null!;

        /// <summary>The key the file is stored under, e.g. "assignments/{guid}.pdf".</summary>
        [Required]
        [MaxLength(StorageKeyMaxLength)]
        public string StorageKey { get; set; } = string.Empty;

        /// <summary>The original file name, without folders.</summary>
        [Required]
        [MaxLength(FileNameMaxLength)]
        public string FileName { get; set; } = string.Empty;

        public long SizeBytes { get; set; }

        public DateTime UploadedOn { get; set; }
    }
}
