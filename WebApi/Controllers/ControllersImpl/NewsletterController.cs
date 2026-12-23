using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using WebApi.Database;
using WebApi.Models.ModelsImpl;
using WebApi.Services;

namespace WebApi.Controllers.ControllersImpl
{
    public class NewsletterRecipientDto
    {
        public string Email { get; set; } = string.Empty;
        public string FirstName { get; set; } = string.Empty;
        public string LastName { get; set; } = string.Empty;
        public bool HasSaveChickenRequest { get; set; }
        public bool HasSaveChickenDriveRequest { get; set; }
    }

    public class NewsletterRecipientStatsDto
    {
        /// <summary>All persons, excluding blacklisted ones.</summary>
        public int TotalPersons { get; set; }

        public int WithEmail { get; set; }

        /// <summary>Persons without an email address (excluded from the recipients).</summary>
        public int WithoutEmail { get; set; }

        /// <summary>Unique email addresses = the actual recipient count.</summary>
        public int UniqueEmails { get; set; }

        /// <summary>Addresses shared by multiple persons (merged into one recipient).</summary>
        public int DuplicateEmails { get; set; }
    }

    public class NewsletterSendBatchRequest
    {
        public string Subject { get; set; } = string.Empty;
        public string Body { get; set; } = string.Empty;
        public List<string> Emails { get; set; } = new List<string>();

        /// <summary>Replaces {name} for recipients without a stored name.</summary>
        public string GenericName { get; set; } = string.Empty;
    }

    public class NewsletterSendResultDto
    {
        public string Email { get; set; } = string.Empty;
        public bool Success { get; set; }
        public string Error { get; set; } = string.Empty;
    }

    public class NewsletterSendBatchResponse
    {
        public List<NewsletterSendResultDto> Results { get; set; } = new List<NewsletterSendResultDto>();
    }

    public class NewsletterSendStatusDto
    {
        public string Email { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string Error { get; set; } = string.Empty;
        public DateTime UpdatedAt { get; set; }
        public string Subject { get; set; } = string.Empty;
    }

    public class NewsletterTestSendRequest
    {
        public string Subject { get; set; } = string.Empty;
        public string Body { get; set; } = string.Empty;
        public string TestEmailAddress { get; set; } = string.Empty;
        public string GenericName { get; set; } = string.Empty;
    }

    [ApiController]
    [Route("api/[controller]")]
    [Authorize(Roles = "Admin")]
    public class NewsletterController : ControllerBase
    {
        private readonly DatabaseContext _db;
        private readonly IEmailService _emailService;
        private readonly IConfiguration _configuration;
        private readonly ILogger<NewsletterController> _logger;

        public NewsletterController(DatabaseContext db, IEmailService emailService, IConfiguration configuration, ILogger<NewsletterController> logger)
        {
            _db = db;
            _emailService = emailService;
            _configuration = configuration;
            _logger = logger;
        }

        /// <summary>
        /// All persons with a non-empty email, except blacklisted persons.
        /// Farms are a separate entity and are not included.
        /// </summary>
        [HttpGet("recipients")]
        public async Task<ActionResult<List<NewsletterRecipientDto>>> GetRecipients()
        {
            var recipients = await GetNewsletterRecipientsAsync();
            return Ok(recipients);
        }

        [HttpGet("recipients/stats")]
        public async Task<ActionResult<NewsletterRecipientStatsDto>> GetRecipientStats()
        {
            var persons = _db.Persons.Where(p => !p.IsBlacklisted);

            var totalPersons = await persons.CountAsync();
            var withEmail = await persons.CountAsync(p => p.Contact.Email != null && p.Contact.Email.Trim() != "");
            var uniqueEmails = await persons
                .Where(p => p.Contact.Email != null && p.Contact.Email.Trim() != "")
                .Select(p => p.Contact.Email.Trim().ToLower())
                .Distinct()
                .CountAsync();

            return Ok(new NewsletterRecipientStatsDto
            {
                TotalPersons = totalPersons,
                WithEmail = withEmail,
                WithoutEmail = totalPersons - withEmail,
                UniqueEmails = uniqueEmails,
                DuplicateEmails = withEmail - uniqueEmails
            });
        }

        /// <summary>
        /// Latest send state per email address (Sent/Failed), used to resume interrupted runs
        /// and to show which emails failed.
        /// </summary>
        [HttpGet("status")]
        public async Task<ActionResult<List<NewsletterSendStatusDto>>> GetStatus()
        {
            var status = await _db.NewsletterSendLogs
                .Select(n => new NewsletterSendStatusDto
                {
                    Email = n.Email,
                    Status = n.Status,
                    Error = n.Error,
                    UpdatedAt = n.UpdatedAt,
                    Subject = n.Subject
                })
                .ToListAsync();

            return Ok(status);
        }

        /// <summary>
        /// Clears the send log so a new campaign can start from scratch.
        /// </summary>
        [HttpDelete("status")]
        public async Task<IActionResult> ResetStatus()
        {
            await _db.NewsletterSendLogs.ExecuteDeleteAsync();
            return Ok();
        }

        /// <summary>
        /// Sends to the given addresses, one at a time with a delay between emails
        /// (Email:NewsletterDelayMilliseconds, default 1000) to avoid spam filters.
        /// Each result is logged, so interrupted runs can be resumed with the remaining addresses.
        /// </summary>
        [HttpPost("send-batch")]
        public async Task<ActionResult<NewsletterSendBatchResponse>> SendBatch([FromBody] NewsletterSendBatchRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Subject))
            {
                return BadRequest(new { error = "Subject is required." });
            }

            if (string.IsNullOrWhiteSpace(request.Body))
            {
                return BadRequest(new { error = "Body is required." });
            }

            var delayMilliseconds = _configuration.GetValue<int?>("Email:NewsletterDelayMilliseconds") ?? 1000;
            var response = new NewsletterSendBatchResponse();

            var existingLogs = await _db.NewsletterSendLogs.ToDictionaryAsync(n => n.Email.ToLowerInvariant());
            var namesByEmail = await LoadNamesByEmailAsync();
            var genericName = string.IsNullOrWhiteSpace(request.GenericName) ? "Rettungs-Community" : request.GenericName.Trim();

            for (var i = 0; i < request.Emails.Count; i++)
            {
                var email = request.Emails[i].Trim();

                if (string.IsNullOrWhiteSpace(email))
                {
                    continue;
                }

                namesByEmail.TryGetValue(email.ToLowerInvariant(), out var storedName);
                var nameForEmail = PersonalizedName(storedName, genericName);
                var salutationForEmail = PersonalizedSalutation(storedName);
                var subjectForEmail = Personalize(request.Subject, nameForEmail, salutationForEmail);
                var bodyForEmail = Personalize(request.Body, nameForEmail, salutationForEmail);

                string? error = null;
                try
                {
                    // Sent individually so recipients do not see each other's addresses.
                    await _emailService.SendEmailAsync(email, subjectForEmail, bodyForEmail);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, $"Newsletter to {email} failed.");
                    error = ex.Message;
                }

                var success = error == null;
                response.Results.Add(new NewsletterSendResultDto
                {
                    Email = email,
                    Success = success,
                    Error = error ?? string.Empty
                });

                var logKey = email.ToLowerInvariant();
                if (!existingLogs.TryGetValue(logKey, out var log))
                {
                    log = new NewsletterSendLog { Email = email, CreatedAt = DateTime.UtcNow };
                    existingLogs[logKey] = log;
                    _db.NewsletterSendLogs.Add(log);
                }

                log.Status = success ? "Sent" : "Failed";
                log.Error = error ?? string.Empty;
                log.Subject = request.Subject;
                log.UpdatedAt = DateTime.UtcNow;
                await _db.SaveChangesAsync();

                if (i < request.Emails.Count - 1 && delayMilliseconds > 0)
                {
                    await Task.Delay(delayMilliseconds);
                }
            }

            return Ok(response);
        }

        [HttpPost("send-test")]
        public async Task<ActionResult<NewsletterSendBatchResponse>> SendTest([FromBody] NewsletterTestSendRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Subject))
            {
                return BadRequest(new { error = "Subject is required." });
            }

            if (string.IsNullOrWhiteSpace(request.Body))
            {
                return BadRequest(new { error = "Body is required." });
            }

            if (string.IsNullOrWhiteSpace(request.TestEmailAddress))
            {
                return BadRequest(new { error = "Test email address is required." });
            }

            var response = new NewsletterSendBatchResponse();
            try
            {
                var genericName = string.IsNullOrWhiteSpace(request.GenericName) ? "Rettungs-Community" : request.GenericName.Trim();
                var subject = Personalize(request.Subject, genericName, GenericSalutation());
                var body = Personalize(request.Body, genericName, GenericSalutation());
                await _emailService.SendEmailAsync(request.TestEmailAddress, subject, body);
                response.Results.Add(new NewsletterSendResultDto { Email = request.TestEmailAddress, Success = true });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"Test newsletter to {request.TestEmailAddress} failed.");
                response.Results.Add(new NewsletterSendResultDto { Email = request.TestEmailAddress, Success = false, Error = ex.Message });
            }

            return Ok(response);
        }

        /// <summary>
        /// Display name per email for the newsletter recipients. Recipients not found
        /// (e.g. a test address) get the generic name.
        /// </summary>
        private async Task<Dictionary<string, (string FirstName, string LastName)>> LoadNamesByEmailAsync()
        {
            var names = await _db.Persons
                .Include(p => p.Contact)
                .Where(p => !p.IsBlacklisted)
                .Where(p => p.Contact.Email != "")
                .Select(p => new { p.Contact.Email, p.Contact.FirstName, p.Contact.LastName })
                .ToListAsync();

            var result = new Dictionary<string, (string, string)>();
            foreach (var entry in names)
            {
                var key = entry.Email.Trim().ToLowerInvariant();
                if (!result.ContainsKey(key))
                {
                    result[key] = (entry.FirstName?.Trim() ?? string.Empty, entry.LastName?.Trim() ?? string.Empty);
                }
            }

            return result;
        }

        private static string PersonalizedName((string FirstName, string LastName) storedName, string genericName)
        {
            var parts = new[] { storedName.FirstName, storedName.LastName }.Where(p => !string.IsNullOrWhiteSpace(p));
            var name = string.Join(" ", parts);

            return string.IsNullOrWhiteSpace(name) ? genericName : name;
        }

        private static string GenericSalutation()
        {
            return "Liebe Hühnerfreundinnen und Hühnerfreunde";
        }

        private static string PersonalizedSalutation((string FirstName, string LastName) storedName)
        {
            var name = PersonalizedName(storedName, string.Empty);
            return string.IsNullOrWhiteSpace(name) ? GenericSalutation() : $"Liebe/r {name}";
        }

        /// <summary>Replaces {anrede} and {name} placeholders with per-recipient values.</summary>
        private static string Personalize(string text, string name, string salutation)
        {
            text = ReplacePlaceholder(text, "{anrede}", salutation);
            return ReplacePlaceholder(text, "{name}", name);
        }

        private static string ReplacePlaceholder(string text, string placeholder, string value)
        {
            if (string.IsNullOrEmpty(text) || !text.Contains(placeholder, StringComparison.OrdinalIgnoreCase))
            {
                return text ?? string.Empty;
            }

            return text.Replace(placeholder, System.Net.WebUtility.HtmlEncode(value), StringComparison.OrdinalIgnoreCase);
        }

        private async Task<List<NewsletterRecipientDto>> GetNewsletterRecipientsAsync()
        {
            var persons = await _db.Persons
                .Include(p => p.Contact)
                .Include(p => p.SaveChickenRequests)
                .Include(p => p.SaveChickenDriveRequests)
                .Where(p => !p.IsBlacklisted)
                .ToListAsync();

            return persons
                .Where(p => !string.IsNullOrWhiteSpace(p.Contact?.Email))
                .GroupBy(p => p.Contact.Email.Trim().ToLowerInvariant())
                .Select(g =>
                {
                    var person = g.First();
                    return new NewsletterRecipientDto
                    {
                        Email = person.Contact.Email.Trim(),
                        FirstName = person.Contact.FirstName ?? string.Empty,
                        LastName = person.Contact.LastName ?? string.Empty,
                        HasSaveChickenRequest = person.SaveChickenRequests.Any(),
                        HasSaveChickenDriveRequest = person.SaveChickenDriveRequests.Any()
                    };
                })
                .OrderBy(r => r.LastName)
                .ThenBy(r => r.FirstName)
                .ToList();
        }
    }
}
