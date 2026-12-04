using System.Text;
using System.Text.Json;
using NyxInsightsWeb.Models;

namespace NyxInsightsWeb.Services
{
    public class AzureMlPredictionService
    {
        private readonly HttpClient _httpClient;
        private readonly IConfiguration _configuration;

        public AzureMlPredictionService(
            HttpClient httpClient,
            IConfiguration configuration)
        {
            _httpClient = httpClient;
            _configuration = configuration;
        }

        public Task<JsonDocument> PredictAsync(Dictionary<string, object?> features) =>
            PostAsync(JsonSerializer.Serialize(new { input_data = features }));

        public Task<JsonDocument> PredictAsync(ModelRequest request) =>
            PostAsync(GoogleHealthDataService.SerializeModelRequest(request));

        private async Task<JsonDocument> PostAsync(string json)
        {
            string? scoringUri = _configuration["NyxPredictor:ScoringUri"];
            string? apiKey = _configuration["NyxPredictor:ApiKey"];

            if (string.IsNullOrWhiteSpace(scoringUri))
                throw new InvalidOperationException("NYX prediction API URL is not configured.");
            if (string.IsNullOrWhiteSpace(apiKey))
                throw new InvalidOperationException("NYX prediction API key is not configured.");

            using var request = new HttpRequestMessage(HttpMethod.Post, scoringUri);
            request.Headers.Add("X-Nyx-Api-Key", apiKey);
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");

            using HttpResponseMessage response = await _httpClient.SendAsync(request);
            string responseBody = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException(
                    $"NYX prediction API returned HTTP {(int)response.StatusCode}.");

            return JsonDocument.Parse(responseBody);
        }
    }
}

