using System;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace NyxInsightsWeb.Models
{
    public class StressSurveyEntry
    {
        [Key]
        public int Id { get; set; }

        [Required]
        public string UserId { get; set; } = string.Empty;

        public DateOnly Date { get; set; }

        public double Score { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime? UpdatedAt { get; set; }
    }

    public class StressCheckInRequest
    {
        [JsonPropertyName("stress_score")]
        public double StressScore { get; set; }

        [JsonPropertyName("date")]
        public string? Date { get; set; }

        [JsonPropertyName("time_zone")]
        public string? TimeZone { get; set; }
    }
}