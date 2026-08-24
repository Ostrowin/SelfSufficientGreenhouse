using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace SSGreenhouse.Server.Migrations
{
    /// <inheritdoc />
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "crop_profiles",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", nullable: false),
                    Version = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    Crop = table.Column<string>(type: "TEXT", nullable: false),
                    OptimizationGoal = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    UpdatedBy = table.Column<string>(type: "TEXT", nullable: true),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    EnvironmentalTargetsJson = table.Column<string>(type: "TEXT", nullable: false),
                    IrrigationStrategyJson = table.Column<string>(type: "TEXT", nullable: false),
                    NutritionStrategyJson = table.Column<string>(type: "TEXT", nullable: false),
                    LightingStrategyJson = table.Column<string>(type: "TEXT", nullable: false),
                    GrowthStagesJson = table.Column<string>(type: "TEXT", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: true),
                    ReplacedByProfileId = table.Column<string>(type: "TEXT", nullable: true),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_crop_profiles", x => new { x.Id, x.Version });
                });

            migrationBuilder.CreateTable(
                name: "crops",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    Category = table.Column<string>(type: "TEXT", nullable: false),
                    DaysToMaturity = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_crops", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "cultivation_images",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CultivationId = table.Column<string>(type: "TEXT", nullable: false),
                    CapturedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    Path = table.Column<string>(type: "TEXT", nullable: false),
                    Stage = table.Column<string>(type: "TEXT", nullable: true),
                    Note = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cultivation_images", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "cultivations",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", nullable: false),
                    GreenhouseId = table.Column<string>(type: "TEXT", nullable: true),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    Crop = table.Column<string>(type: "TEXT", nullable: false),
                    RowIndex = table.Column<int>(type: "INTEGER", nullable: true),
                    PinnedProfileId = table.Column<string>(type: "TEXT", nullable: true),
                    PinnedProfileVersion = table.Column<int>(type: "INTEGER", nullable: true),
                    CropId = table.Column<string>(type: "TEXT", nullable: true),
                    Variety = table.Column<string>(type: "TEXT", nullable: true),
                    PlantedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    PlantCount = table.Column<int>(type: "INTEGER", nullable: true),
                    Stage = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_cultivations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "events",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Ts = table.Column<string>(type: "TEXT", nullable: false),
                    CultivationId = table.Column<string>(type: "TEXT", nullable: false),
                    Type = table.Column<string>(type: "TEXT", nullable: false),
                    Payload = table.Column<string>(type: "TEXT", nullable: false),
                    ReceivedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_events", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "greenhouses",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    WidthM = table.Column<double>(type: "REAL", nullable: true),
                    LengthM = table.Column<double>(type: "REAL", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_greenhouses", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "harvests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CultivationId = table.Column<string>(type: "TEXT", nullable: false),
                    HarvestedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    QuantityKg = table.Column<double>(type: "REAL", nullable: true),
                    QuantityCount = table.Column<int>(type: "INTEGER", nullable: true),
                    Quality = table.Column<string>(type: "TEXT", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_harvests", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "observations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CultivationId = table.Column<string>(type: "TEXT", nullable: false),
                    AtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    Type = table.Column<string>(type: "TEXT", nullable: false),
                    DetailsJson = table.Column<string>(type: "TEXT", nullable: false),
                    HealthRating = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_observations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "safety_rules",
                columns: table => new
                {
                    RuleId = table.Column<string>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    RuleType = table.Column<string>(type: "TEXT", nullable: false),
                    Domain = table.Column<string>(type: "TEXT", nullable: false),
                    Description = table.Column<string>(type: "TEXT", nullable: false),
                    ConditionsJson = table.Column<string>(type: "TEXT", nullable: false),
                    ViolationAction = table.Column<string>(type: "TEXT", nullable: false),
                    Severity = table.Column<string>(type: "TEXT", nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    RationaleUrl = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_safety_rules", x => x.RuleId);
                });

            migrationBuilder.CreateTable(
                name: "sensor_metadata",
                columns: table => new
                {
                    SensorId = table.Column<string>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    SensorType = table.Column<string>(type: "TEXT", nullable: false),
                    Model = table.Column<string>(type: "TEXT", nullable: true),
                    MinRange = table.Column<double>(type: "REAL", nullable: false),
                    MaxRange = table.Column<double>(type: "REAL", nullable: false),
                    Unit = table.Column<string>(type: "TEXT", nullable: true),
                    LocationCultivationId = table.Column<string>(type: "TEXT", nullable: true),
                    LastCalibratedUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    RegisteredAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    IsHealthy = table.Column<bool>(type: "INTEGER", nullable: false),
                    LastReadingUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sensor_metadata", x => x.SensorId);
                });

            migrationBuilder.InsertData(
                table: "crops",
                columns: new[] { "Id", "Category", "DaysToMaturity", "Name" },
                values: new object[,]
                {
                    { "arugula", "leafy-green", 30, "Arugula" },
                    { "basil", "herb", 30, "Basil" },
                    { "beetroot", "root-vegetable", 55, "Beetroot" },
                    { "bell-pepper", "fruiting-vegetable", 70, "Bell pepper" },
                    { "broad-bean", "legume", 80, "Broad bean" },
                    { "broccoli", "brassica", 70, "Broccoli" },
                    { "bush-bean", "legume", 55, "Bush bean" },
                    { "cabbage", "brassica", 80, "Cabbage" },
                    { "carrot", "root-vegetable", 70, "Carrot" },
                    { "cauliflower", "brassica", 75, "Cauliflower" },
                    { "chili-pepper", "fruiting-vegetable", 75, "Chili pepper" },
                    { "chives", "herb", 60, "Chives" },
                    { "cilantro", "herb", 45, "Cilantro" },
                    { "cucumber", "fruiting-vegetable", 55, "Cucumber" },
                    { "dill", "herb", 45, "Dill" },
                    { "dwarf-lemon", "fruit", 200, "Dwarf lemon" },
                    { "eggplant", "fruiting-vegetable", 75, "Eggplant" },
                    { "endive", "leafy-green", 60, "Endive" },
                    { "fennel", "root-vegetable", 80, "Fennel" },
                    { "fig", "fruit", 120, "Fig" },
                    { "grape", "fruit", 150, "Grape" },
                    { "ground-cherry", "fruiting-vegetable", 70, "Ground cherry (physalis)" },
                    { "kale", "leafy-green", 55, "Kale" },
                    { "kohlrabi", "brassica", 55, "Kohlrabi" },
                    { "lambs-lettuce", "leafy-green", 50, "Lamb's lettuce" },
                    { "lemon-balm", "herb", 70, "Lemon balm" },
                    { "lettuce", "leafy-green", 45, "Lettuce" },
                    { "marjoram", "herb", 70, "Marjoram" },
                    { "melon", "fruiting-vegetable", 80, "Melon" },
                    { "microgreens", "microgreen", 14, "Microgreens" },
                    { "mint", "herb", 60, "Mint" },
                    { "mizuna", "leafy-green", 40, "Mizuna" },
                    { "nasturtium", "edible-flower", 50, "Nasturtium" },
                    { "okra", "fruiting-vegetable", 60, "Okra" },
                    { "oregano", "herb", 80, "Oregano" },
                    { "pak-choi", "leafy-green", 45, "Pak choi" },
                    { "parsley", "herb", 70, "Parsley" },
                    { "pea", "legume", 60, "Pea" },
                    { "radish", "root-vegetable", 25, "Radish" },
                    { "rosemary", "herb", 120, "Rosemary" },
                    { "sage", "herb", 75, "Sage" },
                    { "spinach", "leafy-green", 40, "Spinach" },
                    { "spring-onion", "root-vegetable", 60, "Spring onion" },
                    { "squash", "fruiting-vegetable", 90, "Squash" },
                    { "strawberry", "fruit", 90, "Strawberry" },
                    { "swiss-chard", "leafy-green", 50, "Swiss chard" },
                    { "tarragon", "herb", 80, "Tarragon" },
                    { "thyme", "herb", 90, "Thyme" },
                    { "tomatillo", "fruiting-vegetable", 75, "Tomatillo" },
                    { "tomato", "fruiting-vegetable", 65, "Tomato" },
                    { "turnip", "root-vegetable", 50, "Turnip" },
                    { "watercress", "leafy-green", 40, "Watercress" },
                    { "watermelon", "fruiting-vegetable", 85, "Watermelon" },
                    { "wild-strawberry", "fruit", 90, "Wild strawberry" },
                    { "zucchini", "fruiting-vegetable", 50, "Zucchini" }
                });

            migrationBuilder.CreateIndex(
                name: "IX_crop_profiles_CreatedAtUtc",
                table: "crop_profiles",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_crop_profiles_Crop",
                table: "crop_profiles",
                column: "Crop");

            migrationBuilder.CreateIndex(
                name: "IX_crop_profiles_IsActive",
                table: "crop_profiles",
                column: "IsActive");

            migrationBuilder.CreateIndex(
                name: "IX_crops_Category",
                table: "crops",
                column: "Category");

            migrationBuilder.CreateIndex(
                name: "IX_cultivation_images_CultivationId",
                table: "cultivation_images",
                column: "CultivationId");

            migrationBuilder.CreateIndex(
                name: "IX_cultivations_CropId",
                table: "cultivations",
                column: "CropId");

            migrationBuilder.CreateIndex(
                name: "IX_cultivations_GreenhouseId",
                table: "cultivations",
                column: "GreenhouseId");

            migrationBuilder.CreateIndex(
                name: "IX_events_CultivationId",
                table: "events",
                column: "CultivationId");

            migrationBuilder.CreateIndex(
                name: "IX_events_CultivationId_Type_Id",
                table: "events",
                columns: new[] { "CultivationId", "Type", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_events_Ts",
                table: "events",
                column: "Ts");

            migrationBuilder.CreateIndex(
                name: "IX_events_Type",
                table: "events",
                column: "Type");

            migrationBuilder.CreateIndex(
                name: "IX_harvests_CultivationId",
                table: "harvests",
                column: "CultivationId");

            migrationBuilder.CreateIndex(
                name: "IX_observations_CultivationId",
                table: "observations",
                column: "CultivationId");

            migrationBuilder.CreateIndex(
                name: "IX_safety_rules_Domain",
                table: "safety_rules",
                column: "Domain");

            migrationBuilder.CreateIndex(
                name: "IX_safety_rules_IsActive",
                table: "safety_rules",
                column: "IsActive");

            migrationBuilder.CreateIndex(
                name: "IX_safety_rules_Severity",
                table: "safety_rules",
                column: "Severity");

            migrationBuilder.CreateIndex(
                name: "IX_sensor_metadata_IsHealthy",
                table: "sensor_metadata",
                column: "IsHealthy");

            migrationBuilder.CreateIndex(
                name: "IX_sensor_metadata_LastReadingUtc",
                table: "sensor_metadata",
                column: "LastReadingUtc");

            migrationBuilder.CreateIndex(
                name: "IX_sensor_metadata_LocationCultivationId",
                table: "sensor_metadata",
                column: "LocationCultivationId");

            migrationBuilder.CreateIndex(
                name: "IX_sensor_metadata_SensorType",
                table: "sensor_metadata",
                column: "SensorType");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "crop_profiles");

            migrationBuilder.DropTable(
                name: "crops");

            migrationBuilder.DropTable(
                name: "cultivation_images");

            migrationBuilder.DropTable(
                name: "cultivations");

            migrationBuilder.DropTable(
                name: "events");

            migrationBuilder.DropTable(
                name: "greenhouses");

            migrationBuilder.DropTable(
                name: "harvests");

            migrationBuilder.DropTable(
                name: "observations");

            migrationBuilder.DropTable(
                name: "safety_rules");

            migrationBuilder.DropTable(
                name: "sensor_metadata");
        }
    }
}
