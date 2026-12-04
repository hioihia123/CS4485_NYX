using System;
using System.Globalization;
using System.Text.Json;
using NyxInsightsWeb.Models;

namespace NyxInsightsWeb.Services
{
    public static class PredictionStorage
    {
        private static bool ReadNumber(JsonElement obj, string key,
            double min, double max, out double number)
        {
            number = default;
            return obj.ValueKind == JsonValueKind.Object &&
                obj.TryGetProperty(key, out var value) &&
                value.ValueKind == JsonValueKind.Number &&
                value.TryGetDouble(out number) && double.IsFinite(number) &&
                number >= min && number <= max;
        }

        public static bool IsValid(JsonElement root) =>
            root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("model_version", out var version) &&
            version.ValueKind == JsonValueKind.String &&
            !string.IsNullOrWhiteSpace(version.GetString()) &&
            root.TryGetProperty("predictions", out var predictions) &&
            ReadNumber(predictions, "stress_score", 1, 5, out _) &&
            ReadNumber(predictions, "sleep_efficiency_next_night", 0, 100, out _) &&
            root.TryGetProperty("anomaly_detection", out var anomaly) &&
            anomaly.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("input_summary", out var summary) &&
            summary.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("selected_inputs", out var inputs) &&
            inputs.ValueKind == JsonValueKind.Object;

        public static HealthPrediction Create(string userId, string source,
            DayRecord current, JsonElement root, string explanation)
        {
            if (!IsValid(root))
                throw new InvalidOperationException("Invalid V16 prediction response.");

            var daily = current.Daily;
            var predictions = root.GetProperty("predictions");
            return new HealthPrediction
            {
                UserId = userId,
                CreatedAt = DateTime.UtcNow,
                MeasurementDate = DateOnly.ParseExact(current.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture),
                InputSource = source,
                ModelVersion = root.GetProperty("model_version").GetString(),
                ObservedSleepEfficiency = daily.SleepEfficiency,
                Bpm = daily.Bpm,
                MindfulnessSession = daily.MindfulnessSession is bool mindful ? (mindful ? 1d : 0d) : null,
                ExertionPointsPercentage = daily.ExertionPointsPercentage,
                VeryActiveMinutes = daily.VeryActiveMinutes,
                ModeratelyActiveMinutes = daily.ModeratelyActiveMinutes,
                LightlyActiveMinutes = daily.LightlyActiveMinutes,
                SedentaryMinutes = daily.SedentaryMinutes,
                MinutesInDefaultZone1 = daily.Zone1,
                MinutesInDefaultZone2 = daily.Zone2,
                MinutesInDefaultZone3 = daily.Zone3,
                Steps = daily.Steps,
                Calories = daily.Calories,
                StressScore = predictions.GetProperty("stress_score").GetDouble(),
                SleepEfficiencyNextNight = predictions.GetProperty("sleep_efficiency_next_night").GetDouble(),
                AnomalyDetectionJson = root.GetProperty("anomaly_detection").GetRawText(),
                InputSummaryJson = root.GetProperty("input_summary").GetRawText(),
                SelectedInputsJson = root.GetProperty("selected_inputs").GetRawText(),
                AiExplanation = explanation
            };
        }
    }
}
