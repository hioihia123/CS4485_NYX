using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using NyxInsightsWeb.Models;
using NyxInsightsWeb.Services;

namespace NyxInsightsWeb.Controllers
{
    public partial class GoogleHealthController
    {
        [HttpPost("stress-checkin-predict")]
        public async Task<IActionResult> StressCheckInPredict(
            [FromBody] StressCheckInRequest? body, CancellationToken ct)
        {
            if (body == null || double.IsNaN(body.StressScore) ||
                body.StressScore < 1 || body.StressScore > 5)
                return BadRequest(new { error = "stress_score must be a number from 1 to 5." });

            TimeZoneInfo zone;
            try
            {
                zone = TimeZoneInfo.FindSystemTimeZoneById(
                    string.IsNullOrWhiteSpace(body.TimeZone) ? "America/Chicago" : body.TimeZone);
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                return BadRequest(new { error = "Unknown time zone. Use an IANA id such as America/Chicago." });
            }

            DateOnly today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone));
            DateOnly date = today;
            if (!string.IsNullOrWhiteSpace(body.Date) &&
                !DateOnly.TryParseExact(body.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out date))
                return BadRequest(new { error = "date must be in YYYY-MM-DD format." });

            if (date > today)
                return BadRequest(new { error = "The date cannot be in the future." });

            string? userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId))
                return Unauthorized();

            var entry = await _dbContext.StressSurveyEntries
                .FirstOrDefaultAsync(s => s.UserId == userId && s.Date == date, ct);

            if (entry == null)
            {
                _dbContext.StressSurveyEntries.Add(new StressSurveyEntry
                {
                    UserId = userId,
                    Date = date,
                    Score = body.StressScore
                });
            }
            else
            {
                entry.Score = body.StressScore;
                entry.UpdatedAt = DateTime.UtcNow;
            }
            await _dbContext.SaveChangesAsync(ct);

            DateOnly from = date.AddDays(-30);
            Dictionary<DateOnly, double> priorSurveys = await _dbContext.StressSurveyEntries
                .AsNoTracking()
                .Where(s => s.UserId == userId && s.Date >= from && s.Date < date)
                .ToDictionaryAsync(s => s.Date, s => s.Score, ct);

            var (_, token, error) = await GetValidAccessTokenAsync();
            if (error != null) return error;

            try
            {
                var built = await _dataService.BuildModelRequestAsync(
                    token!, date, zone, priorSurveys, 30, ct);

                using JsonDocument result = await _predictionService.PredictAsync(built.Request);

                return Content(JsonSerializer.Serialize(new
                {
                    date = date.ToString("yyyy-MM-dd"),
                    reported_stress_score = body.StressScore,
                    warnings = built.Warnings,
                    prediction = result.RootElement
                }), "application/json");
            }
            catch (GoogleHealthApiException ex)
            {
                return StatusCode(ex.StatusCode, new { error = ex.Message });
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                return StatusCode(504, new { error = "The prediction service timed out. Try again." });
            }
            catch (HttpRequestException)
            {
                return StatusCode(502, new { error = "The prediction service could not complete the request." });
            }
            catch (InvalidOperationException)
            {
                return StatusCode(500, new { error = "The prediction service is not configured." });
            }
        }
    }
}