namespace WebApi.Models.ModelsImpl
{
    /// <summary>
    /// Latest newsletter send state per email address.
    /// Used to show which sends failed and to resume interrupted newsletter runs.
    /// </summary>
    public class NewsletterSendLog : IModel
    {
        public int Id { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }

        public string Email { get; set; } = string.Empty;

        /// <summary>"Sent" or "Failed"</summary>
        public string Status { get; set; } = string.Empty;

        public string Error { get; set; } = string.Empty;

        public string Subject { get; set; } = string.Empty;
    }
}
