using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Threading;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NyxInsightsWeb.Data;
using NyxInsightsWeb.Models;
using NyxInsightsWeb.Services;
using Microsoft.AspNetCore.Identity;

namespace NyxInsightsWeb.Controllers
{
    [Authorize]
    [Route("googlehealth")]
    public partial class GoogleHealthController : Controller
    {
        private readonly GoogleHealthAuthService _authService;
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ApplicationDbContext _dbContext;
        private readonly IDataProtector _tokenProtector;
        private readonly IConfiguration _configuration;
        private readonly GoogleHealthDataService _dataService;
        private readonly AzureMlPredictionService _predictionService;
        private readonly UserManager<IdentityUser> _userManager;
        private readonly FoundryAgentService _foundryAgentService;
        

        public GoogleHealthController(
            GoogleHealthAuthService authService,
            IHttpClientFactory httpClientFactory,
            ApplicationDbContext dbContext,
            IDataProtectionProvider dataProtectionProvider,
            IConfiguration configuration,
            GoogleHealthDataService dataService,
            AzureMlPredictionService predictionService,
            UserManager<IdentityUser> userManager,
            FoundryAgentService foundryAgentService)
        {
            _authService = authService;
            _httpClientFactory = httpClientFactory;
            _dbContext = dbContext;
            _configuration = configuration;
            _dataService = dataService; 
            _predictionService = predictionService;
            _userManager = userManager;
            _foundryAgentService = foundryAgentService;
            _tokenProtector = dataProtectionProvider.CreateProtector(
                "NyxInsights.GoogleHealthTokens.v1");
        }

        [HttpGet("status")]
        [ResponseCache(Location = ResponseCacheLocation.None, NoStore = true)]
        public async Task<IActionResult> GetConnectionStatus()
        {
            string? userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId))
                return Unauthorized();

            var account = await _dbContext.ConnectedHealthAccounts
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.UserId == userId);

            if (account == null)
            {
                return Ok(new
                {
                    connected = false,
                    needsReconnect = false,
                    accessTokenExpired = false,
                    canAutoRefresh = false,
                    lastSyncedAt = (DateTime?)null
                });
            }

            bool hasAccessToken = !string.IsNullOrWhiteSpace(account.EncryptedAccessToken);
            bool hasRefreshToken = !string.IsNullOrWhiteSpace(account.EncryptedRefreshToken);
            bool accessTokenExpired = account.AccessTokenExpiresAt.HasValue &&
                account.AccessTokenExpiresAt.Value <= DateTime.UtcNow.AddMinutes(1);
            bool connected = (hasAccessToken && !accessTokenExpired) || hasRefreshToken;

            return Ok(new
            {
                connected,
                needsReconnect = !connected,
                accessTokenExpired,
                canAutoRefresh = hasRefreshToken,
                lastSyncedAt = account.LastSyncedAt
            });
        }

        [HttpGet("connect")]
        public IActionResult Connect()
        {
            string state = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

            Response.Cookies.Append("GoogleHealthOAuthState", state, new CookieOptions
            {
                HttpOnly = true,
                Secure = true,
                SameSite = SameSiteMode.Lax,
                MaxAge = TimeSpan.FromMinutes(10),
                IsEssential = true,
                Path = "/googlehealth"
            });

            return Redirect(_authService.CreateAuthorizationUrl(state));
        }

        [HttpGet("callback")]
        public async Task<IActionResult> Callback(string? code, string? state, string? error)
        {
            if (!Request.Cookies.TryGetValue("GoogleHealthOAuthState", out string? storedState))
                return BadRequest("OAuth state cookie is missing or expired.");

            Response.Cookies.Delete("GoogleHealthOAuthState", new CookieOptions
            {
                Path = "/googlehealth",
                Secure = true,
                SameSite = SameSiteMode.Lax
            });

            if (string.IsNullOrEmpty(state) || string.IsNullOrEmpty(storedState) ||
                !CryptographicOperations.FixedTimeEquals(
                    Encoding.UTF8.GetBytes(state), Encoding.UTF8.GetBytes(storedState)))
                return BadRequest("Invalid OAuth state.");

            if (!string.IsNullOrEmpty(error))
                return BadRequest("Google authorization was not completed.");

            if (string.IsNullOrWhiteSpace(code))
                return BadRequest("Google did not return an authorization code.");

            string? userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId))
                return Unauthorized();

            var token = await _authService.ExchangeCodeAsync(userId, code);
            if (string.IsNullOrWhiteSpace(token.AccessToken))
                return BadRequest("Google did not return an access token.");

            using var identityRequest = new HttpRequestMessage(
                HttpMethod.Get, "https://health.googleapis.com/v4/users/me/identity");
            identityRequest.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", token.AccessToken);
            identityRequest.Headers.Accept.Add(
                new MediaTypeWithQualityHeaderValue("application/json"));

            var client = _httpClientFactory.CreateClient();
            using var identityResponse = await client.SendAsync(identityRequest);
            string identityBody = await identityResponse.Content.ReadAsStringAsync();

            if (!identityResponse.IsSuccessStatusCode)
            {
                if (identityBody.Contains("ACCOUNT_NOT_LINKED", StringComparison.OrdinalIgnoreCase))
                    return BadRequest("This Google account is not linked to Google Health.");

                return StatusCode((int)identityResponse.StatusCode,
                    "Google Health identity verification failed.");
            }

            string? healthUserId;
            try
            {
                using var document = JsonDocument.Parse(identityBody);
                if (!document.RootElement.TryGetProperty("healthUserId", out var idElement) ||
                    idElement.ValueKind != JsonValueKind.String)
                    return BadRequest("Google Health did not return a valid user identity.");

                healthUserId = idElement.GetString();
            }
            catch (JsonException)
            {
                return StatusCode(502, "Google Health returned invalid identity JSON.");
            }

            if (string.IsNullOrWhiteSpace(healthUserId))
                return BadRequest("Google Health returned an empty user identity.");

            var account = await _dbContext.ConnectedHealthAccounts
                .FirstOrDefaultAsync(a => a.UserId == userId);

            string accessToken = _tokenProtector.Protect(token.AccessToken);
            string? refreshToken = string.IsNullOrWhiteSpace(token.RefreshToken)
                ? null : _tokenProtector.Protect(token.RefreshToken);
            DateTime expiresAt = DateTime.UtcNow.AddSeconds(token.ExpiresInSeconds ?? 3600);

            if (account == null)
            {
                account = new ConnectedHealthAccount
                {
                    UserId = userId,
                    GoogleHealthUserId = healthUserId,
                    EncryptedAccessToken = accessToken,
                    EncryptedRefreshToken = refreshToken,
                    AccessTokenExpiresAt = expiresAt,
                    GrantedScopes = token.Scope,
                    ConnectedAt = DateTime.UtcNow
                };
                _dbContext.ConnectedHealthAccounts.Add(account);
            }
            else
            {
                bool switchedGoogleAccount = account.GoogleHealthUserId != healthUserId;
                account.GoogleHealthUserId = healthUserId;
                account.EncryptedAccessToken = accessToken;

                if (switchedGoogleAccount)
                    account.EncryptedRefreshToken = refreshToken;
                else if (refreshToken != null)
                    account.EncryptedRefreshToken = refreshToken;

                account.AccessTokenExpiresAt = expiresAt;
                account.GrantedScopes = token.Scope;
                account.ConnectedAt = DateTime.UtcNow;
            }

            await _dbContext.SaveChangesAsync();
            TempData["SuccessMessage"] = "Google Health connected successfully!";
            return RedirectToAction("Index", "Home");
        }

        private async Task<(ConnectedHealthAccount? Account, string? Token, IActionResult? Error)>
            GetValidAccessTokenAsync()
        {
            string? userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            if (string.IsNullOrWhiteSpace(userId))
                return (null, null, Unauthorized());

            var account = await _dbContext.ConnectedHealthAccounts
                .FirstOrDefaultAsync(a => a.UserId == userId);

            if (account == null)
                return (null, null, BadRequest("Connect Google Health first."));

            bool tokenIsValid =
                !string.IsNullOrWhiteSpace(account.EncryptedAccessToken) &&
                account.AccessTokenExpiresAt.HasValue &&
                account.AccessTokenExpiresAt.Value > DateTime.UtcNow.AddMinutes(1);

            if (tokenIsValid)
            {
                try
                {
                    return (account,
                        _tokenProtector.Unprotect(account.EncryptedAccessToken), null);
                }
                catch (CryptographicException)
                {
                    return (null, null, StatusCode(500,
                        "The saved Google Health access token cannot be decrypted. Reconnect Google Health."));
                }
            }

            if (string.IsNullOrWhiteSpace(account.EncryptedRefreshToken))
            {
                return (null, null, StatusCode(401,
                    "The Google Health connection needs to be renewed. Reconnect with Google."));
            }

            string refreshToken;
            try
            {
                refreshToken = _tokenProtector.Unprotect(account.EncryptedRefreshToken);
            }
            catch (CryptographicException)
            {
                return (null, null, StatusCode(500,
                    "The saved Google Health refresh token cannot be decrypted. Reconnect Google Health."));
            }

            string? clientId = _configuration["GoogleHealth:ClientId"];
            string? clientSecret = _configuration["GoogleHealth:ClientSecret"];

            if (string.IsNullOrWhiteSpace(clientId) ||
                string.IsNullOrWhiteSpace(clientSecret))
            {
                return (null, null, StatusCode(500,
                    "Google Health OAuth configuration is missing on the server."));
            }

            using var refreshBody = new FormUrlEncodedContent(
                new Dictionary<string, string>
                {
                    ["client_id"] = clientId,
                    ["client_secret"] = clientSecret,
                    ["refresh_token"] = refreshToken,
                    ["grant_type"] = "refresh_token"
                });

            HttpResponseMessage response;
            try
            {
                response = await _httpClientFactory.CreateClient().PostAsync(
                    "https://oauth2.googleapis.com/token", refreshBody);
            }
            catch (HttpRequestException)
            {
                return (null, null, StatusCode(502,
                    "Could not contact Google to renew the access token. Try again."));
            }
            catch (TaskCanceledException)
            {
                return (null, null, StatusCode(504,
                    "Google token renewal timed out. Try again."));
            }

            using (response)
            {
                string responseBody = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    bool invalidGrant = false;
                    try
                    {
                        using var errorDocument = JsonDocument.Parse(responseBody);
                        invalidGrant = errorDocument.RootElement.TryGetProperty(
                            "error", out var errorCode) &&
                            errorCode.GetString() == "invalid_grant";
                    }
                    catch (JsonException)
                    {
                        // Google did not return a parseable error response.
                    }

                    if (invalidGrant)
                    {
                        account.EncryptedRefreshToken = null;
                        await _dbContext.SaveChangesAsync();
                        return (null, null, StatusCode(401,
                            "Google Health authorization has expired or was revoked. Reconnect with Google."));
                    }

                    return (null, null, StatusCode(502,
                        "Google could not renew the access token. Try again or reconnect Google Health."));
                }

                try
                {
                    using var tokenDocument = JsonDocument.Parse(responseBody);
                    var root = tokenDocument.RootElement;

                    if (!root.TryGetProperty("access_token", out var accessTokenValue) ||
                        accessTokenValue.ValueKind != JsonValueKind.String ||
                        !root.TryGetProperty("expires_in", out var expiresValue) ||
                        !expiresValue.TryGetInt32(out int expiresIn) ||
                        expiresIn <= 0)
                    {
                        return (null, null, StatusCode(502,
                            "Google returned an incomplete token renewal response."));
                    }

                    string? newAccessToken = accessTokenValue.GetString();
                    if (string.IsNullOrWhiteSpace(newAccessToken))
                    {
                        return (null, null, StatusCode(502,
                            "Google returned an empty renewed access token."));
                    }

                    account.EncryptedAccessToken =
                        _tokenProtector.Protect(newAccessToken);
                    account.AccessTokenExpiresAt = DateTime.UtcNow.AddSeconds(expiresIn);

                    if (root.TryGetProperty("refresh_token", out var newRefreshValue) &&
                        newRefreshValue.ValueKind == JsonValueKind.String &&
                        !string.IsNullOrWhiteSpace(newRefreshValue.GetString()))
                    {
                        account.EncryptedRefreshToken =
                            _tokenProtector.Protect(newRefreshValue.GetString()!);
                    }

                    await _dbContext.SaveChangesAsync();
                    return (account, newAccessToken, null);
                }
                catch (JsonException)
                {
                    return (null, null, StatusCode(502,
                        "Google returned an invalid token renewal response."));
                }
            }
        }

        private async Task<HttpResponseMessage> SendGoogleRequestAsync(
            HttpMethod method, string url, string accessToken, string? json = null)
        {
            using var request = new HttpRequestMessage(method, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            if (json != null)
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");

            return await _httpClientFactory.CreateClient().SendAsync(request);
        }

        private static object BuildDailyRollupPayload(DateOnly startDate, DateOnly exclusiveEnd, int days)
        {
            static object CivilTime(DateOnly date) => new
            {
                date = new { year = date.Year, month = date.Month, day = date.Day },
                time = new { hours = 0, minutes = 0, seconds = 0 }
            };

            return new
            {
                range = new { start = CivilTime(startDate), end = CivilTime(exclusiveEnd) },
                windowSizeDays = 1,
                pageSize = days
            };
        }

        [HttpPost("sync-steps")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SyncSteps([FromQuery] string? endDate)
        {
            if (!DateOnly.TryParseExact(endDate, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var lastDate) || lastDate == DateOnly.MaxValue ||
                lastDate.DayNumber < 29)
                return BadRequest(new { error = "Choose a valid end date (YYYY-MM-DD)." });

            if (lastDate > DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1)))
                return BadRequest(new { error = "The selected date cannot be in the future." });

            const int days = 30;
            DateOnly firstDate = lastDate.AddDays(1 - days);
            DateOnly exclusiveEnd = lastDate.AddDays(1);

            var (account, token, error) = await GetValidAccessTokenAsync();
            if (error != null) return error;

            string url = "https://health.googleapis.com/v4/users/me/dataTypes/steps/dataPoints:dailyRollUp";
            string payload = JsonSerializer.Serialize(
                BuildDailyRollupPayload(firstDate, exclusiveEnd, days));

            using var response = await SendGoogleRequestAsync(HttpMethod.Post, url, token!, payload);
            string body = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
                return StatusCode((int)response.StatusCode,
                    new { error = "Google Health could not provide step history. Check your permissions or reconnect." });

            var stepsByDate = new Dictionary<string, long>();
            try
            {
                using var document = JsonDocument.Parse(body);
                if (document.RootElement.TryGetProperty("rollupDataPoints", out var points) &&
                    points.ValueKind == JsonValueKind.Array)
                {
                    foreach (var point in points.EnumerateArray())
                    {
                        if (!point.TryGetProperty("civilStartTime", out var civil) ||
                            !civil.TryGetProperty("date", out var dateValue) ||
                            !point.TryGetProperty("steps", out var steps) ||
                            !steps.TryGetProperty("countSum", out var countValue))
                            continue;

                        int year = dateValue.GetProperty("year").GetInt32();
                        int month = dateValue.GetProperty("month").GetInt32();
                        int day = dateValue.GetProperty("day").GetInt32();
                        string dateKey = $"{year:D4}-{month:D2}-{day:D2}";

                        if (DateOnly.TryParseExact(dateKey, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                                DateTimeStyles.None, out var parsedDate) &&
                            parsedDate >= firstDate && parsedDate <= lastDate &&
                            long.TryParse(countValue.ToString(), out long count) && count >= 0)
                            stepsByDate[dateKey] = count;
                    }
                }
            }
            catch (JsonException)
            {
                return StatusCode(502, new { error = "Google Health returned invalid step-history data." });
            }
            catch (InvalidOperationException)
            {
                return StatusCode(502, new { error = "Google Health returned an unexpected step-history format." });
            }

            var history = new List<object>();
            var missingDates = new List<string>();
            long totalSteps = 0;
            long? latestSteps = null;
            string? latestDate = null;

            for (int i = 0; i < days; i++)
            {
                string dateKey = firstDate.AddDays(i).ToString("yyyy-MM-dd");
                if (stepsByDate.TryGetValue(dateKey, out long count))
                {
                    history.Add(new { date = dateKey, steps = count });
                    totalSteps += count;
                    latestDate = dateKey;
                    latestSteps = count;
                }
                else
                {
                    missingDates.Add(dateKey);
                }
            }

            account!.LastSyncedAt = DateTime.UtcNow;
            await _dbContext.SaveChangesAsync();

            return Ok(new
            {
                startDate = firstDate.ToString("yyyy-MM-dd"),
                endDate = lastDate.ToString("yyyy-MM-dd"),
                daysRequested = days,
                daysWithData = history.Count,
                latestDate,
                latestSteps,
                totalSteps,
                history,
                missingDates,
                syncedAt = account.LastSyncedAt
            });
        }

        [HttpGet("test-exercise")]
        public async Task<IActionResult> TestExercise()
        {
            var (account, token, error) = await GetValidAccessTokenAsync();
            if (error != null) return error;

            string url = "https://health.googleapis.com/v4/users/me/dataTypes/exercise/dataPoints";
            using var response = await SendGoogleRequestAsync(HttpMethod.Get, url, token!);
            string body = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
                return StatusCode((int)response.StatusCode, "Google Health exercise request failed.");

            account!.LastSyncedAt = DateTime.UtcNow;
            await _dbContext.SaveChangesAsync();
            return Content(body, "application/json");
        }

        [HttpGet("test-daily-steps")]
        public async Task<IActionResult> TestDailySteps([FromQuery] string date)
        {
            if (!DateOnly.TryParseExact(
                    date,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var parsedDate))
            {
                return BadRequest(new
                {
                    error = "Date must be in yyyy-MM-dd format."
                });
            }

            var tokenResult = await GetValidAccessTokenAsync();

            if (tokenResult.Error != null)
            {
                return tokenResult.Error;
            }

            var accessToken = tokenResult.Token;

            if (string.IsNullOrEmpty(accessToken))
            {
                return Unauthorized(new
                {
                    error = "Google Health is not connected."
                });
            }

            var startDate = parsedDate;
            var endDate = parsedDate.AddDays(1);

            var payload = BuildDailyRollupPayload(
                startDate,
                endDate,
                1);

            var response = await SendGoogleRequestAsync(
                HttpMethod.Post,
                "https://health.googleapis.com/v4/users/me/dataTypes/steps/dataPoints:dailyRollUp",
                accessToken,
                JsonSerializer.Serialize(payload));

            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync();

                return StatusCode((int)response.StatusCode, new
                {
                    error = "Google Health steps request failed.",
                    details = errorBody
                });
            }

            var json = await response.Content.ReadAsStringAsync();

            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            long steps = 0;

            if (root.TryGetProperty("rollupDataPoints", out var rollupDataPoints))
            {
                foreach (var rollupPoint in rollupDataPoints.EnumerateArray())
                {
                    if (rollupPoint.TryGetProperty("steps", out var stepsElement) &&
                        stepsElement.TryGetProperty("countSum", out var countSum))
                    {
                        steps += long.Parse(
                            countSum.GetString() ?? "0",
                            CultureInfo.InvariantCulture);
                    }
                }
            }

            return Ok(new
            {
                date = date,
                steps = steps
            });
        }

        [HttpGet("test-steps-history")]
        public async Task<IActionResult> TestStepsHistory(
            [FromQuery] string? endDate, [FromQuery] int days = 3)
        {
            if (days < 1 || days > 30)
                return BadRequest("Days must be between 1 and 30.");

            if (!DateOnly.TryParseExact(endDate, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out DateOnly selectedEndDate) ||
                selectedEndDate == DateOnly.MaxValue || selectedEndDate.DayNumber < days - 1)
                return BadRequest("Use a valid endDate in YYYY-MM-DD format.");

            DateOnly startDate = selectedEndDate.AddDays(1 - days);
            DateOnly exclusiveEnd = selectedEndDate.AddDays(1);

            var (_, token, error) = await GetValidAccessTokenAsync();
            if (error != null) return error;

            string url = "https://health.googleapis.com/v4/users/me/dataTypes/steps/dataPoints:dailyRollUp";
            string json = JsonSerializer.Serialize(BuildDailyRollupPayload(startDate, exclusiveEnd, days));

            using var response = await SendGoogleRequestAsync(HttpMethod.Post, url, token!, json);
            string body = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
                return StatusCode((int)response.StatusCode, "Google Health steps history request failed.");

            var stepCounts = new Dictionary<string, long>();
            try
            {
                using var document = JsonDocument.Parse(body);
                if (document.RootElement.TryGetProperty("rollupDataPoints", out var points) &&
                    points.ValueKind == JsonValueKind.Array)
                {
                    foreach (var point in points.EnumerateArray())
                    {
                        if (!point.TryGetProperty("civilStartTime", out var civil) ||
                            !civil.TryGetProperty("date", out var dateValue) ||
                            !point.TryGetProperty("steps", out var stepsValue) ||
                            !stepsValue.TryGetProperty("countSum", out var countValue))
                            continue;

                        int year = dateValue.GetProperty("year").GetInt32();
                        int month = dateValue.GetProperty("month").GetInt32();
                        int day = dateValue.GetProperty("day").GetInt32();
                        string key = $"{year:D4}-{month:D2}-{day:D2}";

                        if (long.TryParse(countValue.ToString(), out long count) && count >= 0)
                            stepCounts[key] = count;
                    }
                }
            }
            catch (JsonException)
            {
                return StatusCode(502, "Google Health returned invalid steps JSON.");
            }

            var history = new List<object>();
            var missingDates = new List<string>();

            for (int i = 0; i < days; i++)
            {
                string key = startDate.AddDays(i).ToString("yyyy-MM-dd");
                if (stepCounts.TryGetValue(key, out long count))
                    history.Add(new { date = key, steps = count });
                else
                    missingDates.Add(key);
            }

            return Json(new
            {
                startDate = startDate.ToString("yyyy-MM-dd"),
                endDate = selectedEndDate.ToString("yyyy-MM-dd"),
                daysRequested = days,
                history,
                missingDates
            });
        }

        [HttpGet("test-heart-rate")]
        public async Task<IActionResult> TestHeartRate([FromQuery] string? date)
        {
            if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out DateOnly selectedDate) ||
                selectedDate == DateOnly.MaxValue)
                return BadRequest("Use a valid date in YYYY-MM-DD format.");

            var (_, token, error) = await GetValidAccessTokenAsync();
            if (error != null) return error;

            string startDate = selectedDate.ToString("yyyy-MM-dd");
            string endDate = selectedDate.AddDays(1).ToString("yyyy-MM-dd");

            string filter = $"heart_rate.sample_time.civil_time >= \"{startDate}\" AND " +
                            $"heart_rate.sample_time.civil_time < \"{endDate}\"";

            string url = "https://health.googleapis.com/v4/users/me/dataTypes/heart-rate/dataPoints" +
                        "?pageSize=100&filter=" + Uri.EscapeDataString(filter);

            using var response = await SendGoogleRequestAsync(HttpMethod.Get, url, token!);
            string body = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
                return StatusCode(
                    (int)response.StatusCode,
                    "Google Health heart-rate request failed.");

            using JsonDocument doc = JsonDocument.Parse(body);

            double bpmSum = 0;
            int bpmCount = 0;

            if (doc.RootElement.TryGetProperty("dataPoints", out JsonElement dataPoints))
            {
                foreach (JsonElement dataPoint in dataPoints.EnumerateArray())
                {
                    if (!dataPoint.TryGetProperty("heartRate", out JsonElement heartRate))
                        continue;

                    if (!heartRate.TryGetProperty("beatsPerMinute", out JsonElement bpmElement))
                        continue;

                    string? bpmString = bpmElement.GetString();

                    if (double.TryParse(
                            bpmString,
                            NumberStyles.Float,
                            CultureInfo.InvariantCulture,
                            out double bpm))
                    {
                        bpmSum += bpm;
                        bpmCount++;
                    }
                }
            }

            double? averageBpm = bpmCount > 0
                ? bpmSum / bpmCount
                : null;

            return Ok(new
            {
                date = startDate,
                bpm = averageBpm,
                samples = bpmCount
            });
        }

        [HttpGet("test-daily-calories")]
        public async Task<IActionResult> TestDailyCalories([FromQuery] string date)
        {
            if (!DateOnly.TryParseExact(
                    date,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var parsedDate))
            {
                return BadRequest(new
                {
                    error = "Date must be in yyyy-MM-dd format."
                });
            }

            var tokenResult = await GetValidAccessTokenAsync();

            if (tokenResult.Error != null)
            {
                return tokenResult.Error;
            }

            var accessToken = tokenResult.Token;

            if (string.IsNullOrEmpty(accessToken))
            {
                return Unauthorized(new
                {
                    error = "Google Health is not connected."
                });
            }

            var startDate = parsedDate;
            var endDate = parsedDate.AddDays(1);

            var payload = BuildDailyRollupPayload(
                startDate,
                endDate,
                1);

            var response = await SendGoogleRequestAsync(
                HttpMethod.Post,
                "https://health.googleapis.com/v4/users/me/dataTypes/total-calories/dataPoints:dailyRollUp",
                accessToken,
                JsonSerializer.Serialize(payload));

            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync();

                return StatusCode((int)response.StatusCode, new
                {
                    error = "Google Health calories request failed.",
                    details = errorBody
                });
            }

            var json = await response.Content.ReadAsStringAsync();

            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            double calories = 0;

            if (root.TryGetProperty("rollupDataPoints", out var rollupDataPoints))
            {
                foreach (var rollupPoint in rollupDataPoints.EnumerateArray())
                {
                    if (rollupPoint.TryGetProperty(
                            "totalCalories",
                            out var totalCalories))
                    {
                        if (totalCalories.TryGetProperty(
                                "kcalSum",
                                out var kcalSum))
                        {
                            calories += kcalSum.GetDouble();
                        }
                    }
                }
            }

            return Ok(new
            {
                date = date,
                calories = calories
            });
        }

        [HttpGet("test-daily-activity")]
        public async Task<IActionResult> TestDailyActivity([FromQuery] string? date)
        {
            if (!DateOnly.TryParseExact(
                    date,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out DateOnly selectedDate))
            {
                return BadRequest("Use a valid date in YYYY-MM-DD format.");
            }

            var (_, token, error) = await GetValidAccessTokenAsync();
            if (error != null)
                return error;

            string url =
                "https://health.googleapis.com/v4/users/me/dataTypes/active-minutes/dataPoints:dailyRollUp";

            var payload = new
            {
                range = new
                {
                    start = new
                    {
                        date = new
                        {
                            year = selectedDate.Year,
                            month = selectedDate.Month,
                            day = selectedDate.Day
                        }
                    },
                    end = new
                    {
                        date = new
                        {
                            year = selectedDate.AddDays(1).Year,
                            month = selectedDate.AddDays(1).Month,
                            day = selectedDate.AddDays(1).Day
                        }
                    }
                },
                windowSizeDays = 1,
                pageSize = 1
            };

            string json = JsonSerializer.Serialize(payload);

            using var response = await SendGoogleRequestAsync(
                HttpMethod.Post,
                url,
                token!,
                json);

            string body = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                return StatusCode(
                    (int)response.StatusCode,
                    $"Google Health daily activity request failed: {body}");
            }

            return Content(body, "application/json");
        }

        [HttpGet("test-daily-heart-rate-zones")]
        public async Task<IActionResult> TestDailyHeartRateZones([FromQuery] string date)
        {
            if (!DateOnly.TryParseExact(
                    date,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var parsedDate))
            {
                return BadRequest(new
                {
                    error = "Date must be in yyyy-MM-dd format."
                });
            }

            var tokenResult = await GetValidAccessTokenAsync();

            if (tokenResult.Error != null)
            {
                return tokenResult.Error;
            }

            var accessToken = tokenResult.Token;

            if (string.IsNullOrEmpty(accessToken))
            {
                return Unauthorized(new
                {
                    error = "Google Health is not connected."
                });
            }

            var startDate = parsedDate;
            var endDate = parsedDate.AddDays(1);

            var payload = BuildDailyRollupPayload(
                startDate,
                endDate,
                1);

            var response = await SendGoogleRequestAsync(
                HttpMethod.Post,
                "https://health.googleapis.com/v4/users/me/dataTypes/time-in-heart-rate-zone/dataPoints:dailyRollUp",
                accessToken,
                JsonSerializer.Serialize(payload));

            if (!response.IsSuccessStatusCode)
            {
                var errorBody = await response.Content.ReadAsStringAsync();

                return StatusCode((int)response.StatusCode, new
                {
                    error = "Google Health heart-rate-zone request failed.",
                    details = errorBody
                });
            }

            var json = await response.Content.ReadAsStringAsync();

            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            double lightMinutes = 0;
            double moderateMinutes = 0;
            double vigorousMinutes = 0;

            if (root.TryGetProperty("rollupDataPoints", out var rollupDataPoints))
            {
                foreach (var rollupPoint in rollupDataPoints.EnumerateArray())
                {
                    if (!rollupPoint.TryGetProperty(
                            "timeInHeartRateZone",
                            out var timeInHeartRateZone))
                    {
                        continue;
                    }

                    if (!timeInHeartRateZone.TryGetProperty(
                            "timeInHeartRateZones",
                            out var zones))
                    {
                        continue;
                    }

                    foreach (var zone in zones.EnumerateArray())
                    {
                        var zoneName = zone.GetProperty("heartRateZone").GetString();
                        var duration = zone.GetProperty("duration").GetString();

                        if (string.IsNullOrEmpty(zoneName) ||
                            string.IsNullOrEmpty(duration))
                        {
                            continue;
                        }

                        var secondsString = duration.TrimEnd('s');

                        if (!double.TryParse(
                                secondsString,
                                NumberStyles.Float,
                                CultureInfo.InvariantCulture,
                                out var seconds))
                        {
                            continue;
                        }

                        var minutes = seconds / 60.0;

                        switch (zoneName)
                        {
                            case "LIGHT":
                                lightMinutes += minutes;
                                break;

                            case "MODERATE":
                                moderateMinutes += minutes;
                                break;

                            case "VIGOROUS":
                                vigorousMinutes += minutes;
                                break;
                        }
                    }
                }
            }

            return Ok(new
            {
                date = date,
                minutes_in_default_zone_1 = lightMinutes,
                minutes_in_default_zone_2 = moderateMinutes,
                minutes_in_default_zone_3 = vigorousMinutes
            });
        }

        [HttpGet("test-sleep")]
        public async Task<IActionResult> TestSleep([FromQuery] string? date)
        {
            if (!DateOnly.TryParseExact(
                    date,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out DateOnly selectedDate))
            {
                return BadRequest("Use a valid date in YYYY-MM-DD format.");
            }

            var (_, token, error) = await GetValidAccessTokenAsync();
            if (error != null)
                return error;

            DateOnly nextDate = selectedDate.AddDays(1);

            string filter =
                $"sleep.interval.civil_end_time >= \"{selectedDate:yyyy-MM-dd}\" " +
                $"AND sleep.interval.civil_end_time < \"{nextDate:yyyy-MM-dd}\"";

            string url =
                "https://health.googleapis.com/v4/users/me/dataTypes/sleep/dataPoints:reconcile" +
                $"?filter={Uri.EscapeDataString(filter)}&pageSize=25";

            using var response = await SendGoogleRequestAsync(
                HttpMethod.Get,
                url,
                token!);

            string body = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                return StatusCode(
                    (int)response.StatusCode,
                    $"Google Health sleep request failed: {body}");
            }

            using JsonDocument doc = JsonDocument.Parse(body);

            double totalMinutesAsleep = 0;
            double totalMinutesInSleepPeriod = 0;
            int sleepRecords = 0;

            if (doc.RootElement.TryGetProperty("dataPoints", out JsonElement dataPoints))
            {
                foreach (JsonElement dataPoint in dataPoints.EnumerateArray())
                {
                    if (!dataPoint.TryGetProperty("sleep", out JsonElement sleep))
                        continue;

                    if (!sleep.TryGetProperty("summary", out JsonElement summary))
                        continue;

                    if (!summary.TryGetProperty(
                            "minutesAsleep",
                            out JsonElement asleepElement))
                        continue;

                    if (!summary.TryGetProperty(
                            "minutesInSleepPeriod",
                            out JsonElement periodElement))
                        continue;

                    if (!double.TryParse(
                            asleepElement.GetString(),
                            NumberStyles.Float,
                            CultureInfo.InvariantCulture,
                            out double minutesAsleep))
                    {
                        continue;
                    }

                    if (!double.TryParse(
                            periodElement.GetString(),
                            NumberStyles.Float,
                            CultureInfo.InvariantCulture,
                            out double minutesInSleepPeriod))
                    {
                        continue;
                    }

                    if (minutesInSleepPeriod <= 0)
                        continue;

                    totalMinutesAsleep += minutesAsleep;
                    totalMinutesInSleepPeriod += minutesInSleepPeriod;
                    sleepRecords++;
                }
            }

            double? sleepEfficiency = totalMinutesInSleepPeriod > 0
                ? (totalMinutesAsleep / totalMinutesInSleepPeriod) * 100.0
                : null;

            return Ok(new
            {
                date = selectedDate.ToString("yyyy-MM-dd"),
                sleep_efficiency = sleepEfficiency,
                minutes_asleep = totalMinutesAsleep,
                minutes_in_sleep_period = totalMinutesInSleepPeriod,
                sleep_records = sleepRecords
            });
        }

        
        [HttpGet("test-daily-activity-level")]
        public async Task<IActionResult> TestDailyActivityLevel(
            [FromQuery] string date)
        {
            if (!DateOnly.TryParse(
                    date,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out DateOnly selectedDate))
            {
                return BadRequest(new
                {
                    error = "Invalid date. Use YYYY-MM-DD."
                });
            }

            var (account, token, error) =
                await GetValidAccessTokenAsync();

            if (error != null)
                return error;

            DateOnly nextDate =
                selectedDate.AddDays(1);

            string filter =
                $"activity_level.interval.civil_start_time >= \"{selectedDate:yyyy-MM-dd}\" " +
                $"AND activity_level.interval.civil_start_time < \"{nextDate:yyyy-MM-dd}\"";

            string url =
                "https://health.googleapis.com/v4/users/me/" +
                "dataTypes/activity-level/dataPoints" +
                $"?filter={Uri.EscapeDataString(filter)}" +
                "&pageSize=10000";

            using var response =
                await SendGoogleRequestAsync(
                    HttpMethod.Get,
                    url,
                    token!);

            string body =
                await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                return StatusCode(
                    (int)response.StatusCode,
                    new
                    {
                        error =
                            "Google Health activity-level request failed.",
                        details = body
                    });
            }

            return Content(
                body,
                "application/json");
        }

        [HttpGet("test-daily-active-minutes")]
        public async Task<IActionResult> TestDailyActiveMinutes(
            [FromQuery] string? date)
        {
            if (!DateOnly.TryParseExact(
                    date,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out DateOnly selectedDate))
            {
                return BadRequest("Use a valid date in YYYY-MM-DD format.");
            }

            var (_, token, error) = await GetValidAccessTokenAsync();

            if (error != null)
                return error;

            string url =
                "https://health.googleapis.com/v4/users/me/dataTypes/active-minutes/dataPoints:dailyRollUp";

            var payload = new
            {
                range = new
                {
                    start = new
                    {
                        date = new
                        {
                            year = selectedDate.Year,
                            month = selectedDate.Month,
                            day = selectedDate.Day
                        }
                    },
                    end = new
                    {
                        date = new
                        {
                            year = selectedDate.AddDays(1).Year,
                            month = selectedDate.AddDays(1).Month,
                            day = selectedDate.AddDays(1).Day
                        }
                    }
                },
                windowSizeDays = 1,
                pageSize = 1
            };

            string json = JsonSerializer.Serialize(payload);

            using var response = await SendGoogleRequestAsync(
                HttpMethod.Post,
                url,
                token!,
                json);

            string body = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                return StatusCode(
                    (int)response.StatusCode,
                    new
                    {
                        error = "Google Health daily active-minutes request failed.",
                        details = body
                    });
            }

            long lightlyActiveMinutes = 0;
            long moderatelyActiveMinutes = 0;
            long veryActiveMinutes = 0;

            try
            {
                using var document = JsonDocument.Parse(body);

                if (document.RootElement.TryGetProperty(
                        "rollupDataPoints",
                        out JsonElement rollupPoints) &&
                    rollupPoints.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement point in rollupPoints.EnumerateArray())
                    {
                        if (!point.TryGetProperty(
                                "activeMinutes",
                                out JsonElement activeMinutes))
                            continue;

                        if (!activeMinutes.TryGetProperty(
                                "activeMinutesRollupByActivityLevel",
                                out JsonElement activityLevels) ||
                            activityLevels.ValueKind != JsonValueKind.Array)
                            continue;

                        foreach (JsonElement activityLevel in activityLevels.EnumerateArray())
                        {
                            if (!activityLevel.TryGetProperty(
                                    "activityLevel",
                                    out JsonElement levelElement))
                                continue;

                            if (!activityLevel.TryGetProperty(
                                    "activeMinutesSum",
                                    out JsonElement minutesElement))
                                continue;

                            string? level = levelElement.GetString();

                            if (!long.TryParse(
                                    minutesElement.ToString(),
                                    out long minutes) ||
                                minutes < 0)
                                continue;

                            switch (level)
                            {
                                case "LIGHT":
                                    lightlyActiveMinutes += minutes;
                                    break;

                                case "MODERATE":
                                    moderatelyActiveMinutes += minutes;
                                    break;

                                case "VIGOROUS":
                                    veryActiveMinutes += minutes;
                                    break;
                            }
                        }
                    }
                }
            }
            catch (JsonException)
            {
                return StatusCode(
                    502,
                    new
                    {
                        error = "Google Health returned invalid active-minutes JSON."
                    });
            }

            return Ok(new
            {
                date = selectedDate.ToString("yyyy-MM-dd"),
                lightly_active_minutes = lightlyActiveMinutes,
                moderately_active_minutes = moderatelyActiveMinutes,
                very_active_minutes = veryActiveMinutes
            });
        }

        [HttpGet("test-daily-activity-summary")]
        public async Task<IActionResult> TestDailyActivitySummary(
            [FromQuery] string? date)
        {
            if (!DateOnly.TryParseExact(
                    date,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out DateOnly selectedDate))
            {
                return BadRequest("Use a valid date in YYYY-MM-DD format.");
            }

            var (_, token, error) = await GetValidAccessTokenAsync();

            if (error != null)
                return error;



            string activeMinutesUrl =
                "https://health.googleapis.com/v4/users/me/dataTypes/active-minutes/dataPoints:dailyRollUp";

            var activeMinutesPayload = new
            {
                range = new
                {
                    start = new
                    {
                        date = new
                        {
                            year = selectedDate.Year,
                            month = selectedDate.Month,
                            day = selectedDate.Day
                        }
                    },
                    end = new
                    {
                        date = new
                        {
                            year = selectedDate.AddDays(1).Year,
                            month = selectedDate.AddDays(1).Month,
                            day = selectedDate.AddDays(1).Day
                        }
                    }
                },
                windowSizeDays = 1,
                pageSize = 1
            };

            string activeMinutesJson =
                JsonSerializer.Serialize(activeMinutesPayload);

            using var activeMinutesResponse =
                await SendGoogleRequestAsync(
                    HttpMethod.Post,
                    activeMinutesUrl,
                    token!,
                    activeMinutesJson);

            string activeMinutesBody =
                await activeMinutesResponse.Content.ReadAsStringAsync();

            if (!activeMinutesResponse.IsSuccessStatusCode)
            {
                return StatusCode(
                    (int)activeMinutesResponse.StatusCode,
                    new
                    {
                        error =
                            "Google Health active-minutes request failed.",
                        details = activeMinutesBody
                    });
            }

            long lightlyActiveMinutes = 0;
            long moderatelyActiveMinutes = 0;
            long veryActiveMinutes = 0;

            try
            {
                using var document =
                    JsonDocument.Parse(activeMinutesBody);

                if (document.RootElement.TryGetProperty(
                        "rollupDataPoints",
                        out JsonElement rollupPoints) &&
                    rollupPoints.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement point
                        in rollupPoints.EnumerateArray())
                    {
                        if (!point.TryGetProperty(
                                "activeMinutes",
                                out JsonElement activeMinutes))
                            continue;

                        if (!activeMinutes.TryGetProperty(
                                "activeMinutesRollupByActivityLevel",
                                out JsonElement activityLevels) ||
                            activityLevels.ValueKind != JsonValueKind.Array)
                            continue;

                        foreach (JsonElement activityLevel
                            in activityLevels.EnumerateArray())
                        {
                            if (!activityLevel.TryGetProperty(
                                    "activityLevel",
                                    out JsonElement levelElement))
                                continue;

                            if (!activityLevel.TryGetProperty(
                                    "activeMinutesSum",
                                    out JsonElement minutesElement))
                                continue;

                            string? level = levelElement.GetString();

                            if (!long.TryParse(
                                    minutesElement.ToString(),
                                    out long minutes) ||
                                minutes < 0)
                                continue;

                            switch (level)
                            {
                                case "LIGHT":
                                    lightlyActiveMinutes += minutes;
                                    break;

                                case "MODERATE":
                                    moderatelyActiveMinutes += minutes;
                                    break;

                                case "VIGOROUS":
                                    veryActiveMinutes += minutes;
                                    break;
                            }
                        }
                    }
                }
            }
            catch (JsonException)
            {
                return StatusCode(
                    502,
                    new
                    {
                        error =
                            "Google Health returned invalid active-minutes JSON."
                    });
            }


            DateOnly nextDate =
                selectedDate.AddDays(1);

            string sleepFilter =
                $"sleep.interval.civil_end_time >= \"{selectedDate:yyyy-MM-dd}\" " +
                $"AND sleep.interval.civil_end_time < \"{nextDate:yyyy-MM-dd}\"";

            string sleepUrl =
                "https://health.googleapis.com/v4/users/me/" +
                "dataTypes/sleep/dataPoints:reconcile" +
                $"?filter={Uri.EscapeDataString(sleepFilter)}&pageSize=25";

            using var sleepResponse =
                await SendGoogleRequestAsync(
                    HttpMethod.Get,
                    sleepUrl,
                    token!);

            string sleepBody =
                await sleepResponse.Content.ReadAsStringAsync();

            if (!sleepResponse.IsSuccessStatusCode)
            {
                return StatusCode(
                    (int)sleepResponse.StatusCode,
                    new
                    {
                        error =
                            "Google Health sleep request failed.",
                        details = sleepBody
                    });
            }

            long sleepMinutes = 0;

            try
            {
                using var document =
                    JsonDocument.Parse(sleepBody);

                if (document.RootElement.TryGetProperty(
                        "dataPoints",
                        out JsonElement dataPoints) &&
                    dataPoints.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement dataPoint
                        in dataPoints.EnumerateArray())
                    {
                        if (!dataPoint.TryGetProperty(
                                "sleep",
                                out JsonElement sleep))
                            continue;

                        if (!sleep.TryGetProperty(
                                "summary",
                                out JsonElement summary))
                            continue;

                        if (!summary.TryGetProperty(
                                "minutesAsleep",
                                out JsonElement minutesAsleep))
                            continue;

                        if (long.TryParse(
                                minutesAsleep.ToString(),
                                out long minutes) &&
                            minutes >= 0)
                        {
                            sleepMinutes += minutes;
                        }
                    }
                }
            }
            catch (JsonException)
            {
                return StatusCode(
                    502,
                    new
                    {
                        error =
                            "Google Health returned invalid sleep JSON."
                    });
            }


            long sedentaryMinutes =
                Math.Max(
                    0,
                    1440
                    - sleepMinutes
                    - lightlyActiveMinutes
                    - moderatelyActiveMinutes
                    - veryActiveMinutes);

            return Ok(new
            {
                date = selectedDate.ToString("yyyy-MM-dd"),

                sleep_minutes = sleepMinutes,

                lightly_active_minutes =
                    lightlyActiveMinutes,

                moderately_active_minutes =
                    moderatelyActiveMinutes,

                very_active_minutes =
                    veryActiveMinutes,

                sedentary_minutes =
                    sedentaryMinutes
            });
        }

        [HttpGet("test-heart-rate-rollup")]
        public async Task<IActionResult> TestHeartRateRollup([FromQuery] string? date)
        {
            if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out DateOnly selectedDate))
                return BadRequest("Use a valid date in YYYY-MM-DD format.");

            var (_, token, error) = await GetValidAccessTokenAsync();
            if (error != null) return error;

            string json = JsonSerializer.Serialize(
                BuildDailyRollupPayload(selectedDate, selectedDate.AddDays(1), 1));

            using var response = await SendGoogleRequestAsync(
                HttpMethod.Post,
                "https://health.googleapis.com/v4/users/me/dataTypes/heart-rate/dataPoints:dailyRollUp",
                token!, json);

            string body = await response.Content.ReadAsStringAsync();
            return StatusCode((int)response.StatusCode, body);   
        }

        [HttpGet("test-daily-heart-rate-zones-raw")]
        public async Task<IActionResult> TestDailyHeartRateZonesRaw()
        {
            var (_, token, error) = await GetValidAccessTokenAsync();
            if (error != null) return error;

            using var response = await SendGoogleRequestAsync(
                HttpMethod.Get,
                "https://health.googleapis.com/v4/users/me/dataTypes/daily-heart-rate-zones/dataPoints?pageSize=3",
                token!);

            string body = await response.Content.ReadAsStringAsync();
            return StatusCode((int)response.StatusCode, body);   
        }

        [HttpGet("test-model-input")]
        public async Task<IActionResult> TestModelInput(
            [FromQuery] string? date, [FromQuery] string? tz, [FromQuery] bool raw = false,
            CancellationToken ct = default)
        {
            if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var predictionDate))
                return BadRequest("Use a valid date in YYYY-MM-DD format.");

            TimeZoneInfo zone;
            try
            {
                zone = TimeZoneInfo.FindSystemTimeZoneById(
                    string.IsNullOrWhiteSpace(tz) ? "America/Chicago" : tz);
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                return BadRequest("Unknown time zone. Use an IANA id such as America/Chicago.");
            }

            var (_, token, error) = await GetValidAccessTokenAsync();
            if (error != null) return error;

            try
            {
                var result = await _dataService.BuildModelRequestAsync(
                    token!, predictionDate, zone, surveyScores: null, historyDays: 30, ct);

                string requestJson = GoogleHealthDataService.SerializeModelRequest(result.Request);

                if (raw)
                    return Content(requestJson, "application/json");

                string warningsJson = JsonSerializer.Serialize(result.Warnings);
                return Content($"{{\"warnings\":{warningsJson},\"request\":{requestJson}}}", "application/json");
            }
            catch (GoogleHealthApiException ex)
            {
                return StatusCode(ex.StatusCode, new { error = ex.Message });
            }
        }

        [HttpGet("test-daily-history")]
        public async Task<IActionResult> TestDailyHistory([FromQuery] string? endDate, CancellationToken ct)
        {
            if (!DateOnly.TryParseExact(endDate, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var end))
                return BadRequest("Use a valid endDate in YYYY-MM-DD format.");

            var (_, token, error) = await GetValidAccessTokenAsync();
            if (error != null) return error;

            try
            {
                return Ok(await _dataService.GetDailyHistoryAsync(token!, end, 31, ct));
            }
            catch (GoogleHealthApiException ex)
            {
                return StatusCode(ex.StatusCode, new { error = ex.Message });
            }
        }

        [HttpGet("test-predict")]
        public async Task<IActionResult> TestPredict(
            [FromQuery] string? date, [FromQuery] string? tz, CancellationToken ct)
        {
            if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var predictionDate))
                return BadRequest("Use a valid date in YYYY-MM-DD format.");

            TimeZoneInfo zone;
            try { zone = TimeZoneInfo.FindSystemTimeZoneById(string.IsNullOrWhiteSpace(tz) ? "America/Chicago" : tz); }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            { return BadRequest("Unknown time zone."); }

            var (_, token, error) = await GetValidAccessTokenAsync();
            if (error != null) return error;

            try
            {
                var built = await _dataService.BuildModelRequestAsync(token!, predictionDate, zone, null, 30, ct);
                using JsonDocument result = await _predictionService.PredictAsync(built.Request);
                return Content(
                    JsonSerializer.Serialize(new { warnings = built.Warnings, prediction = result.RootElement }),
                    "application/json");
            }
            catch (GoogleHealthApiException ex)
            {
                return StatusCode(ex.StatusCode, new { error = ex.Message });
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                return StatusCode(504, "The prediction service timed out. It may be starting up. Try again.");
            }
            catch (HttpRequestException)
            {
                return StatusCode(502, "Could not reach the prediction service.");
            }
        }

        [HttpPost("predict")]
        public async Task<IActionResult> Predict(
            [FromBody] StressCheckInRequest request,
            CancellationToken ct)
        {
            if (request == null)
                return BadRequest("Request body is required.");

            if (request.StressScore < 1 || request.StressScore > 5)
                return BadRequest("Stress score must be between 1 and 5.");

            if (!DateOnly.TryParseExact(
                    request.Date,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var predictionDate))
            {
                return BadRequest(new{error = "Prediction date must use YYYY-MM-DD format."});
            }

            TimeZoneInfo zone;
            try
            {
                zone = TimeZoneInfo.FindSystemTimeZoneById(
                    string.IsNullOrWhiteSpace(request.TimeZone)
                        ? "America/Chicago"
                        : request.TimeZone);
            }
            catch (Exception ex) when (
                ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                return BadRequest("Unknown time zone.");
            }

	    DateOnly today = DateOnly.FromDateTime(
    TimeZoneInfo.ConvertTimeFromUtc(
        DateTime.UtcNow,
        zone));

	    if (predictionDate > today){
    		return BadRequest(new {error = "The prediction date cannot be in the future."});
	    }

	    string? userId = User.FindFirstValue(ClaimTypes.NameIdentifier);

	    if (string.IsNullOrWhiteSpace(userId)){
    		return Unauthorized();
	    }

            var (_, token, error) = await GetValidAccessTokenAsync();
            if (error != null)
                return error;

            try
            {
                
		/*  Find the user's survey for this date. */

		var existingSurvey = await _dbContext.StressSurveyEntries.FirstOrDefaultAsync(entry => entry.UserId == userId &&  entry.Date == predictionDate,ct);


		/*  Insert or update the survey. */

		if (existingSurvey == null){
    			var newSurvey = new StressSurveyEntry {
       				UserId = userId,
        			Date = predictionDate,
        			Score = request.StressScore,
        			CreatedAt = DateTime.UtcNow
			};

  			 _dbContext.StressSurveyEntries.Add(newSurvey);
		}
		else{
		    existingSurvey.Score = request.StressScore;
		    existingSurvey.UpdatedAt = DateTime.UtcNow;
		}


		/*Save the actual survey score. */

		await _dbContext.SaveChangesAsync(ct);


		/* Retrieve the previous 30 days of surveys. */

		DateOnly historyStart = predictionDate.AddDays(-30);

		Dictionary<DateOnly, double> surveyScores =
    await _dbContext.StressSurveyEntries
        	.AsNoTracking()
        	.Where(entry =>entry.UserId == userId &&
            		entry.Date >= historyStart &&
            		entry.Date < predictionDate)
        	.ToDictionaryAsync(
            		entry => entry.Date,
           		entry => entry.Score,
           		ct);


                var built = await _dataService.BuildModelRequestAsync(
                    token!,
                    predictionDate,
                    zone,
                    surveyScores,
                    30,
                    ct);

                using JsonDocument result =
                    await _predictionService.PredictAsync(built.Request);
                
                

                var current = built.Request.InputData.Current;
                var daily = current.Daily;

                if (!PredictionStorage.IsValid(result.RootElement))
                {
                    return StatusCode(502, new { error = "The V16 service returned an incomplete or invalid prediction." });
                }

                string predictionJson = result.RootElement.GetRawText();

                string prompt = $"""
                    You are the analysis assistant on the Nyx Insights wellness dashboard.
                    The dashboard already shows what the scores are. Your job is to explain the reasoning behind the stress estimate, the sleep estimate and the anomaly check, with a detailed analysis backed by the user's own numbers.
                    Write for a general audience: short sentences, everyday words, friendly tone.

                    Prediction results:
                    {predictionJson}

                    The user's measured Fitbit data for {built.Request.InputData.Current.Date}. The predictions were made from this data. null means not recorded:
                    {JsonSerializer.Serialize(built.Request.InputData.Current.Daily)}

                    The user's measured Fitbit data for up to 7 days before that, oldest first. null means not recorded:
                    {JsonSerializer.Serialize(built.Request.InputData.History.Where(day => string.CompareOrdinal(day.Date, built.Request.InputData.Current.Date) < 0).OrderByDescending(day => day.Date, StringComparer.Ordinal).Take(7).OrderBy(day => day.Date, StringComparer.Ordinal).Select(day => new { date = day.Date, daily = day.Daily }))}

                    What the prediction results mean:
                    - stress_score is predicted stress on a 1 to 5 scale (1 = very low, 5 = very high).
                    - sleep_efficiency_next_night is the predicted percentage of time in bed spent asleep on the next night.
                    - sleep_prediction_details: when prediction_rule is "baseline + predicted delta", the sleep estimate starts from personal_sleep_baseline (the user's typical sleep level) and adds predicted_change_from_baseline (the adjustment made from this day's data).
                    - anomaly_detection: for each estimate, personal_7day compares it with the user's 7-day average (baseline). std_used is how much that value normally varies from day to day. deviation is the estimate minus the average. An estimate is flagged as an anomaly only when it is more than threshold times std_used away from the average (is_anomaly true). days_used is how many recent days were available.
                    - population.percentile P means the estimate is higher than about P% of people. population.baseline is the typical value for other people.
                    - The results do not say which metrics influenced the estimates most.

                    What the measured metrics mean:
                    - bpm: average heart rate for the day, in beats per minute.
                    - steps: total steps for the day.
                    - calories: total calories burned for the day.
                    - very_active_minutes: minutes of intense movement, like running or hard exercise.
                    - moderately_active_minutes: minutes of moderate movement, like brisk walking.
                    - lightly_active_minutes: minutes of light movement, like slow walking, chores or moving around the house.
                    - sedentary_minutes: minutes spent sitting or lying still while awake.
                    - minutes_in_default_zone_1: call it "Minutes in heart rate zone 1". Minutes your heart rate was raised to a light exercise level, like during a brisk walk.
                    - minutes_in_default_zone_2: call it "Minutes in heart rate zone 2". Minutes your heart rate was at a moderate exercise level, like during a jog.
                    - minutes_in_default_zone_3: call it "Minutes in heart rate zone 3". Minutes your heart rate was at a very high exercise level, like during hard running.
                    - exertion_points_percentage: progress toward the daily exertion goal, as a percentage.
                    - mindfulness_session: whether a mindfulness session was logged.
                    - sleep_efficiency: percentage of time in bed spent asleep.

                    General patterns you may use (describe them only as "often linked with", never as a fact about this user):
                    - Less physical activity than usual (fewer steps, fewer active minutes) is often linked with higher stress and less restful sleep.
                    - Regular moderate or intense activity is often linked with lower stress and better sleep.
                    - More sedentary time is often linked with higher stress.
                    - A higher average heart rate than usual can be linked with stress, but also with exercise, so mention both possibilities.
                    - Higher stress is often linked with less restful sleep the following night, and lower stress with more restful sleep.
                    - Do not claim any other link between a metric and stress or sleep.

                    Accuracy rules (most important):
                    - Never make up a metric or a number. Every number you write must appear in the inputs above.
                    - Before you answer, check every number in your response against the inputs. Fix or remove any number you cannot find there.
                    - Do not calculate averages of measured metrics. To compare this day with recent days, give the lowest and highest values from the recent days.
                    - A measured value that is not null is available and should be used. If a value is null or missing, do not guess it. Say it is missing, so that part cannot be explained further.
                    - The results do not rank metrics by influence. Pick the 3 measured Fitbit metrics that stand out most when this day is compared with the recent days, and call them the metrics that "stood out". Never call them the most influential metrics, and never say a metric caused or drove an estimate.
                    - "What stood out" may only list measured Fitbit metrics from the metric list above. Never list the stress score, the sleep estimate, averages, percentiles or comparisons with other people there.
                    - Do not multiply or calculate thresholds. Use the threshold sentence exactly as written in the template.
                    - Never give a confidence level, percentage or correlation number for the link between stress and sleep, because none is provided.
                    - Sleep compared with your typical level: use sleep_prediction_details.predicted_change_from_baseline. Under -2 is "below", -2 to -0.3 is "slightly below", -0.3 to 0.3 is "close to", 0.3 to 2 is "slightly above", over 2 is "above".
                    - Matching rules for "How your stress and sleep line up": high stress with sleep below or slightly below typical "matches the pattern well". Moderate stress with sleep slightly below typical "loosely matches the pattern". Low stress with sleep above or slightly above typical "matches the pattern well". Any other combination "does not clearly follow the pattern". Describe this only as numbers lining up, never as stress causing a change in sleep.
                    - If sleep_efficiency for this day is null, end the "What stood out" list for sleep with this sentence on its own line: "Sleep was not recorded this day, so the estimate relies on your activity and your recent nights."
                    - When you explain how a metric relates to stress or sleep, describe it as a general pattern that is "often linked with" stress or sleep, not as a fact about this user.

                    Style rules:
                    - Stress label: below 2.5 is "low", 2.5 to 3.5 is "moderate", above 3.5 is "high". Examples: 2.4 is low, 2.6 is moderate, 3.6 is high.
                    - Percentiles: write them as ordinals (1st, 2nd, 3rd, 4th, 11th, 21st, 41st).
                    - Refer to the measured data as "this day", not "today".
                    - Never use the words z-score, baseline, deviation, std, JSON or model. Say "your typical level" or "your 7-day average" instead.
                    - If a metric's name is more than 2 words (for example Lightly active minutes, Very active minutes, Minutes in heart rate zone 1 or Exertion points percentage), always explain in plain words what it means right after you name it, using the metric list above. Shorter, obvious metrics (steps, calories, heart rate) need no explanation.
                    - Round heart rate, steps, minutes and percentages to whole numbers, and stress to 1 decimal.
                    - Plain text only: no bold text or markdown symbols. Numbered lines like "1." are allowed. No tips, advice or follow-up questions.
                    - Do not diagnose medical conditions.

                    Now write the response by filling in the template below. Keep every heading exactly as written, in the same order, with a blank line between sections.
                    Replace each <...> with your own text. Never output the < or > characters, square brackets or any of the rules above.
                    Start your response with "Stress:" and end it with the support paragraph. Write nothing before or after.
                    
                    START OF TEMPLATE

                    Stress: <score to 1 decimal> out of 5 (<stress label>)
                    What stood out:
                    1. <Fitbit metric name, written in plain words>: <value this day>, compared with <lowest> to <highest> over your recent days. <If the metric name is more than 2 words, a sentence starting with "This means" that explains the metric, using the metric list above.> <Which general pattern from the list above this fits, for stress.>
                    2. <same format for the second metric>
                    3. <same format for the third metric>
                    What this suggests: <2 or 3 sentences tying the three metrics together and explaining why a <stress label> estimate fits this day's pattern.>

                    Sleep: <predicted percentage as a whole number>% expected sleep efficiency for the next night
                    How this estimate was formed: The estimate starts from your typical sleep level of <personal_sleep_baseline as a whole number>% and adjusts it by <predicted_change_from_baseline to 1 decimal> points based on this day's data.
                    What stood out:
                    1. <Fitbit metric name, written in plain words>: <value this day>, compared with <lowest> to <highest> over your recent days. <If the metric name is more than 2 words, a sentence starting with "This means" that explains the metric, using the metric list above.> <Which general pattern from the list above this fits, for sleep.>
                    2. <same format for the second metric>
                    3. <same format for the third metric>
                    What this suggests: <2 or 3 sentences tying it together.>

                    How your stress and sleep line up:
                    Shared signals: <Name the Fitbit metrics that appear in both "What stood out" lists above, then say these showed up in both your stress and sleep estimates. If no metric appears in both lists, write "Your stress and sleep estimates stood out for different metrics.">
                    How the numbers match: Your <stress label> stress estimate of <score> sits alongside a sleep estimate of <percentage>%, which is <slightly below, close to, slightly above, below or above> your typical sleep level of <personal_sleep_baseline as a whole number>%. This <matches the pattern well, loosely matches the pattern, or does not clearly follow the pattern> that higher stress tends to go with less restful sleep the next night.

                    Anomaly check: <"No anomaly detected" or name what is unusual>
                    Stress compared with your recent days: Your estimate of <score> compares with your 7-day average of <stress average to 1 decimal>, based on the past week. Your stress normally varies by about <stress std_used to 1 decimal> points from day to day, so this difference is <small, moderate or large>. Nyx only flags a value when it is more than <threshold> times your normal day-to-day variation away from your average.
                    Sleep compared with your recent days: Your estimate of <percentage>% compares with your 7-day average of <sleep average as a whole number>%, based on the past week. Your sleep normally varies by about <sleep std_used as a whole number> percentage points from night to night, so this difference is <small, moderate or large>. Nyx only flags a value when it is more than <threshold> times your normal variation away from your average.
                    Compared with other people: <Stress is in the <ordinal> percentile and sleep is in the <ordinal> percentile. Explain what each means in plain words, including the typical value for other people.>
                    Why this result: <2 sentences explaining why the anomaly check came out the way it did.>

                    External resources for UTD students
                    If stress ever starts to feel like too much, support is available. The UT Dallas Student Counseling Center (SCC) is dedicated to providing high-quality student mental health services. Visit https://counseling.utdallas.edu/ for more information.

                    END OF TEMPLATE 
                    """;

                string explanation;

                try
                {
                    explanation =
                        await _foundryAgentService.GetExplanationAsync(prompt);
                }
                catch (Exception ex)
                {
                    explanation =
                        "AI explanation failed: " + ex.Message;
                }

                var user = await _userManager.GetUserAsync(User);

                if (user == null)
                    return Unauthorized();

                var record = PredictionStorage.Create(
                    user.Id, "Google Health", built.Request.InputData.Current,
                    result.RootElement, explanation);

                _dbContext.HealthPredictions.Add(record);
                await _dbContext.SaveChangesAsync(ct);

                return Content(
                    JsonSerializer.Serialize(new
                    {
                        warnings = built.Warnings,
                        prediction = result.RootElement,
                        explanation = explanation
                    }),
                    "application/json");
            }
            catch (GoogleHealthApiException ex)
            {
                return StatusCode(ex.StatusCode, new { error = ex.Message });
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested)
            {
                return StatusCode(
                    504,
                    "The prediction service timed out. It may be starting up. Try again.");
            }
            catch (HttpRequestException)
            {
                return StatusCode(
                    502,
                    "Could not reach the prediction service.");
            }
        }

        private static double GetDouble(JsonElement element)
        {
            if (element.ValueKind == JsonValueKind.Number &&
                element.TryGetDouble(out double number))
            {
                return number;
            }

            if (element.ValueKind == JsonValueKind.String &&
                double.TryParse(
                    element.GetString(),
                    NumberStyles.Float,
                    CultureInfo.InvariantCulture,
                    out double parsed))
            {
                return parsed;
            }

            return 0;
        }
    }
}
