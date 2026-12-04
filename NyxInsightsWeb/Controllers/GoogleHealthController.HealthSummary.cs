using System;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Mvc;
using NyxInsightsWeb.Services;

namespace NyxInsightsWeb.Controllers
{
    public partial class GoogleHealthController
    {
        // Authorization and route prefix are inherited from the other partial declaration.
        [HttpGet("health-summary")]
        [ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
        public async Task<IActionResult> HealthSummary(
            [FromQuery] string? endDate, [FromQuery] string? tz,
            [FromQuery] int days = 30, CancellationToken ct = default)
        {
            if (days is not (7 or 14 or 30))
                return BadRequest(new { error = "Choose 7, 14 or 30 days." });
            if (!DateOnly.TryParseExact(endDate, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var end) || end.DayNumber < days - 1 || end == DateOnly.MaxValue)
                return BadRequest(new { error = "Choose a valid date (YYYY-MM-DD)." });
            TimeZoneInfo zone;
            try { zone = TimeZoneInfo.FindSystemTimeZoneById(string.IsNullOrWhiteSpace(tz) ? "America/Chicago" : tz); }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            { return BadRequest(new { error = "Invalid time zone." }); }
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, zone));
            if (end > today) return BadRequest(new { error = "The selected date cannot be in the future." });
            try
            {
                var (_, token, error) = await GetValidAccessTokenAsync();
                if (error != null) return error;
                var dailyTask = _dataService.GetDailyHistoryAsync(token!, end, days, ct);
                var hourlyTask = _dataService.GetHourlyAsync(token!, end, zone, ct);
                await Task.WhenAll(dailyTask, hourlyTask);
                var daily = await dailyTask;
                var (hours, hourlyWarnings) = await hourlyTask;
                // Do not return upstream error bodies, credentials or survey data.
                var warnings = daily.Warnings.Concat(hourlyWarnings)
                    .Select(w => w.Split(':', 2)[0] + ": some measurements could not be retrieved.")
                    .Distinct().ToArray();
                return Ok(new {
                    source = "Google Health", endDate = end.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    startDate = end.AddDays(1 - days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    daysRequested = days, timeZone = zone.Id, partialDay = end == today,
                    days = daily.Days.Select(d => new { date = d.Date, daily = d.Daily }),
                    hourly = hours, warnings
                });
            }
            catch (GoogleHealthApiException ex) when (ex.StatusCode is 401 or 403)
            { return StatusCode(ex.StatusCode, new { error = "Google Health authorization or permissions need attention. Reconnect with Google." }); }
            catch (GoogleHealthApiException ex) when (ex.StatusCode == 429)
            { return StatusCode(429, new { error = "Google Health request limit reached. Try again later." }); }
            catch (GoogleHealthApiException)
            { return StatusCode(502, new { error = "Google Health could not provide measurements." }); }
            catch (HttpRequestException)
            { return StatusCode(502, new { error = "Could not contact Google Health." }); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            { return StatusCode(504, new { error = "Google Health request timed out. Try again." }); }
        }
    }
}
