using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NyxInsightsWeb.Migrations
{
    /// <inheritdoc />
    public partial class EnhanceV16PredictionStorage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<double>(
                name: "VeryActiveMinutes",
                table: "HealthPredictions",
                type: "double precision",
                nullable: true,
                oldClrType: typeof(double),
                oldType: "double precision");

            migrationBuilder.AlterColumn<double>(
                name: "Steps",
                table: "HealthPredictions",
                type: "double precision",
                nullable: true,
                oldClrType: typeof(double),
                oldType: "double precision");

            migrationBuilder.AlterColumn<double>(
                name: "SedentaryMinutes",
                table: "HealthPredictions",
                type: "double precision",
                nullable: true,
                oldClrType: typeof(double),
                oldType: "double precision");

            migrationBuilder.AlterColumn<double>(
                name: "ModeratelyActiveMinutes",
                table: "HealthPredictions",
                type: "double precision",
                nullable: true,
                oldClrType: typeof(double),
                oldType: "double precision");

            migrationBuilder.AlterColumn<double>(
                name: "MinutesInDefaultZone3",
                table: "HealthPredictions",
                type: "double precision",
                nullable: true,
                oldClrType: typeof(double),
                oldType: "double precision");

            migrationBuilder.AlterColumn<double>(
                name: "MinutesInDefaultZone2",
                table: "HealthPredictions",
                type: "double precision",
                nullable: true,
                oldClrType: typeof(double),
                oldType: "double precision");

            migrationBuilder.AlterColumn<double>(
                name: "MinutesInDefaultZone1",
                table: "HealthPredictions",
                type: "double precision",
                nullable: true,
                oldClrType: typeof(double),
                oldType: "double precision");

            migrationBuilder.AlterColumn<double>(
                name: "MindfulnessSession",
                table: "HealthPredictions",
                type: "double precision",
                nullable: true,
                oldClrType: typeof(double),
                oldType: "double precision");

            migrationBuilder.AlterColumn<double>(
                name: "LightlyActiveMinutes",
                table: "HealthPredictions",
                type: "double precision",
                nullable: true,
                oldClrType: typeof(double),
                oldType: "double precision");

            migrationBuilder.AlterColumn<double>(
                name: "ExertionPointsPercentage",
                table: "HealthPredictions",
                type: "double precision",
                nullable: true,
                oldClrType: typeof(double),
                oldType: "double precision");

            migrationBuilder.AlterColumn<double>(
                name: "Calories",
                table: "HealthPredictions",
                type: "double precision",
                nullable: true,
                oldClrType: typeof(double),
                oldType: "double precision");

            migrationBuilder.AlterColumn<double>(
                name: "Bpm",
                table: "HealthPredictions",
                type: "double precision",
                nullable: true,
                oldClrType: typeof(double),
                oldType: "double precision");

            migrationBuilder.AddColumn<string>(
                name: "AnomalyDetectionJson",
                table: "HealthPredictions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InputSource",
                table: "HealthPredictions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InputSummaryJson",
                table: "HealthPredictions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "MeasurementDate",
                table: "HealthPredictions",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ModelVersion",
                table: "HealthPredictions",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "ObservedSleepEfficiency",
                table: "HealthPredictions",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SelectedInputsJson",
                table: "HealthPredictions",
                type: "text",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_HealthPredictions_UserId_CreatedAt",
                table: "HealthPredictions",
                columns: new[] { "UserId", "CreatedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_HealthPredictions_UserId_CreatedAt",
                table: "HealthPredictions");

            migrationBuilder.DropColumn(
                name: "AnomalyDetectionJson",
                table: "HealthPredictions");

            migrationBuilder.DropColumn(
                name: "InputSource",
                table: "HealthPredictions");

            migrationBuilder.DropColumn(
                name: "InputSummaryJson",
                table: "HealthPredictions");

            migrationBuilder.DropColumn(
                name: "MeasurementDate",
                table: "HealthPredictions");

            migrationBuilder.DropColumn(
                name: "ModelVersion",
                table: "HealthPredictions");

            migrationBuilder.DropColumn(
                name: "ObservedSleepEfficiency",
                table: "HealthPredictions");

            migrationBuilder.DropColumn(
                name: "SelectedInputsJson",
                table: "HealthPredictions");

            migrationBuilder.AlterColumn<double>(
                name: "VeryActiveMinutes",
                table: "HealthPredictions",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0,
                oldClrType: typeof(double),
                oldType: "double precision",
                oldNullable: true);

            migrationBuilder.AlterColumn<double>(
                name: "Steps",
                table: "HealthPredictions",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0,
                oldClrType: typeof(double),
                oldType: "double precision",
                oldNullable: true);

            migrationBuilder.AlterColumn<double>(
                name: "SedentaryMinutes",
                table: "HealthPredictions",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0,
                oldClrType: typeof(double),
                oldType: "double precision",
                oldNullable: true);

            migrationBuilder.AlterColumn<double>(
                name: "ModeratelyActiveMinutes",
                table: "HealthPredictions",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0,
                oldClrType: typeof(double),
                oldType: "double precision",
                oldNullable: true);

            migrationBuilder.AlterColumn<double>(
                name: "MinutesInDefaultZone3",
                table: "HealthPredictions",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0,
                oldClrType: typeof(double),
                oldType: "double precision",
                oldNullable: true);

            migrationBuilder.AlterColumn<double>(
                name: "MinutesInDefaultZone2",
                table: "HealthPredictions",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0,
                oldClrType: typeof(double),
                oldType: "double precision",
                oldNullable: true);

            migrationBuilder.AlterColumn<double>(
                name: "MinutesInDefaultZone1",
                table: "HealthPredictions",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0,
                oldClrType: typeof(double),
                oldType: "double precision",
                oldNullable: true);

            migrationBuilder.AlterColumn<double>(
                name: "MindfulnessSession",
                table: "HealthPredictions",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0,
                oldClrType: typeof(double),
                oldType: "double precision",
                oldNullable: true);

            migrationBuilder.AlterColumn<double>(
                name: "LightlyActiveMinutes",
                table: "HealthPredictions",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0,
                oldClrType: typeof(double),
                oldType: "double precision",
                oldNullable: true);

            migrationBuilder.AlterColumn<double>(
                name: "ExertionPointsPercentage",
                table: "HealthPredictions",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0,
                oldClrType: typeof(double),
                oldType: "double precision",
                oldNullable: true);

            migrationBuilder.AlterColumn<double>(
                name: "Calories",
                table: "HealthPredictions",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0,
                oldClrType: typeof(double),
                oldType: "double precision",
                oldNullable: true);

            migrationBuilder.AlterColumn<double>(
                name: "Bpm",
                table: "HealthPredictions",
                type: "double precision",
                nullable: false,
                defaultValue: 0.0,
                oldClrType: typeof(double),
                oldType: "double precision",
                oldNullable: true);
        }
    }
}
