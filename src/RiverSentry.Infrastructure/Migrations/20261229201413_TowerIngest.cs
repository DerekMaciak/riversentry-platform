using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RiverSentry.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TowerIngest : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsSimulated",
                table: "Devices",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "LastIngestAt",
                table: "Devices",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Incidents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ScopeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OriginNode = table.Column<long>(type: "bigint", nullable: false),
                    OriginSequence = table.Column<long>(type: "bigint", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Incidents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TowerEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LogId = table.Column<long>(type: "bigint", nullable: false),
                    Sequence = table.Column<long>(type: "bigint", nullable: false),
                    Fingerprint = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Record = table.Column<byte[]>(type: "varbinary(64)", maxLength: 64, nullable: false),
                    Type = table.Column<byte>(type: "tinyint", nullable: false),
                    AlarmKind = table.Column<byte>(type: "tinyint", nullable: false),
                    Cause = table.Column<byte>(type: "tinyint", nullable: false),
                    Reality = table.Column<byte>(type: "tinyint", nullable: false),
                    IncidentNode = table.Column<long>(type: "bigint", nullable: false),
                    IncidentSequence = table.Column<long>(type: "bigint", nullable: false),
                    ReceivedFromNode = table.Column<long>(type: "bigint", nullable: false),
                    Hops = table.Column<int>(type: "int", nullable: false),
                    PhoneSession = table.Column<int>(type: "int", nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReceivedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    GatewayDeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TowerEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TowerEvents_Devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TowerKeys",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SecretHash = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RevokedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RevokedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    LastUsedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TowerKeys", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TowerKeys_Devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TowerLogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LogId = table.Column<long>(type: "bigint", nullable: false),
                    SavedUpTo = table.Column<long>(type: "bigint", nullable: false),
                    Newest = table.Column<long>(type: "bigint", nullable: false),
                    LostCount = table.Column<long>(type: "bigint", nullable: false),
                    ReusedCount = table.Column<int>(type: "int", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    GatewayDeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TowerLogs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TowerLogs_Devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TowerPhones",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LogId = table.Column<long>(type: "bigint", nullable: false),
                    Session = table.Column<int>(type: "int", nullable: false),
                    Role = table.Column<byte>(type: "tinyint", nullable: false),
                    BondId = table.Column<long>(type: "bigint", nullable: false),
                    PhoneTime = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Latitude = table.Column<double>(type: "float", nullable: true),
                    Longitude = table.Column<double>(type: "float", nullable: true),
                    InstallId = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    Manufacturer = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    Model = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    Os = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    AppVersion = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    Person = table.Column<string>(type: "nvarchar(255)", maxLength: 255, nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TowerPhones", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TowerPhones_Devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "TowerReports",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MeasuredAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    GatewayDeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LogId = table.Column<long>(type: "bigint", nullable: false),
                    NewestSequence = table.Column<long>(type: "bigint", nullable: false),
                    State = table.Column<byte>(type: "tinyint", nullable: false),
                    WaterInputs = table.Column<byte>(type: "tinyint", nullable: true),
                    BatteryVolts = table.Column<double>(type: "float", nullable: true),
                    DcVolts = table.Column<double>(type: "float", nullable: true),
                    FirmwareVersion = table.Column<long>(type: "bigint", nullable: false),
                    HealthFormat = table.Column<byte>(type: "tinyint", nullable: false),
                    HealthOverall = table.Column<byte>(type: "tinyint", nullable: false),
                    FullTestAgeMinutes = table.Column<int>(type: "int", nullable: true),
                    FaultMask = table.Column<long>(type: "bigint", nullable: false),
                    PassMask = table.Column<long>(type: "bigint", nullable: false),
                    UnknownMask = table.Column<long>(type: "bigint", nullable: false),
                    FirmwareMask = table.Column<long>(type: "bigint", nullable: false),
                    ConfigMask = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TowerReports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TowerReports_Devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "IncidentTowers",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IncidentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LogId = table.Column<long>(type: "bigint", nullable: false),
                    OnSequence = table.Column<long>(type: "bigint", nullable: true),
                    OffSequence = table.Column<long>(type: "bigint", nullable: true),
                    AlarmKind = table.Column<byte>(type: "tinyint", nullable: false),
                    Cause = table.Column<byte>(type: "tinyint", nullable: false),
                    Reality = table.Column<byte>(type: "tinyint", nullable: false),
                    ReceivedFromNode = table.Column<long>(type: "bigint", nullable: false),
                    Hops = table.Column<int>(type: "int", nullable: false),
                    PhoneSession = table.Column<int>(type: "int", nullable: false),
                    OnAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    OffAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    OnReceivedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    OffReceivedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    EndedByReportAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IncidentTowers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_IncidentTowers_Devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_IncidentTowers_Incidents_IncidentId",
                        column: x => x.IncidentId,
                        principalTable: "Incidents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Incidents_ScopeId_OriginNode_OriginSequence",
                table: "Incidents",
                columns: new[] { "ScopeId", "OriginNode", "OriginSequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Incidents_StartedAt",
                table: "Incidents",
                column: "StartedAt");

            migrationBuilder.CreateIndex(
                name: "IX_IncidentTowers_DeviceId_IsActive",
                table: "IncidentTowers",
                columns: new[] { "DeviceId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_IncidentTowers_IncidentId_DeviceId",
                table: "IncidentTowers",
                columns: new[] { "IncidentId", "DeviceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TowerEvents_DeviceId_LogId_Sequence_Fingerprint",
                table: "TowerEvents",
                columns: new[] { "DeviceId", "LogId", "Sequence", "Fingerprint" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TowerEvents_DeviceId_ReceivedAt",
                table: "TowerEvents",
                columns: new[] { "DeviceId", "ReceivedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_TowerKeys_DeviceId",
                table: "TowerKeys",
                column: "DeviceId");

            migrationBuilder.CreateIndex(
                name: "IX_TowerLogs_DeviceId_LogId",
                table: "TowerLogs",
                columns: new[] { "DeviceId", "LogId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TowerPhones_DeviceId_LogId_Session",
                table: "TowerPhones",
                columns: new[] { "DeviceId", "LogId", "Session" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TowerReports_DeviceId_MeasuredAt",
                table: "TowerReports",
                columns: new[] { "DeviceId", "MeasuredAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IncidentTowers");

            migrationBuilder.DropTable(
                name: "TowerEvents");

            migrationBuilder.DropTable(
                name: "TowerKeys");

            migrationBuilder.DropTable(
                name: "TowerLogs");

            migrationBuilder.DropTable(
                name: "TowerPhones");

            migrationBuilder.DropTable(
                name: "TowerReports");

            migrationBuilder.DropTable(
                name: "Incidents");

            migrationBuilder.DropColumn(
                name: "IsSimulated",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "LastIngestAt",
                table: "Devices");
        }
    }
}
