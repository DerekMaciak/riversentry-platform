using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RiverSentry.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TowerIdentity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsPlatformTechnician",
                table: "Users",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "BootCounter",
                table: "TowerReports",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<bool>(
                name: "NeedsReview",
                table: "TowerReports",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<byte[]>(
                name: "Signature",
                table: "TowerReports",
                type: "varbinary(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "SignatureKeyId",
                table: "TowerReports",
                type: "varbinary(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "SignedStatus",
                table: "TowerReports",
                type: "varbinary(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "UptimeSeconds",
                table: "TowerReports",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<byte>(
                name: "Verification",
                table: "TowerReports",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0);

            migrationBuilder.AddColumn<byte[]>(
                name: "ContentHash",
                table: "TowerPhones",
                type: "varbinary(32)",
                maxLength: 32,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "NeedsReview",
                table: "TowerPhones",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<byte[]>(
                name: "Signature",
                table: "TowerPhones",
                type: "varbinary(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "SignatureKeyId",
                table: "TowerPhones",
                type: "varbinary(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "Verification",
                table: "TowerPhones",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0);

            migrationBuilder.AddColumn<bool>(
                name: "NeedsReview",
                table: "TowerEvents",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<byte[]>(
                name: "Signature",
                table: "TowerEvents",
                type: "varbinary(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "SignatureKeyId",
                table: "TowerEvents",
                type: "varbinary(8)",
                maxLength: 8,
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "Verification",
                table: "TowerEvents",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0);

            migrationBuilder.AddColumn<bool>(
                name: "Verified",
                table: "LicensedEvents",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "Verified",
                table: "IncidentTowers",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<long>(
                name: "VerifiedLogId",
                table: "IncidentTowers",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "VerifiedOffSequence",
                table: "IncidentTowers",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "VerifiedOnReceivedAt",
                table: "IncidentTowers",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "VerifiedOnSequence",
                table: "IncidentTowers",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TowerIdentityKeys",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Algorithm = table.Column<byte>(type: "tinyint", nullable: false),
                    PublicKey = table.Column<byte[]>(type: "varbinary(64)", maxLength: 64, nullable: false),
                    SealingPublicKey = table.Column<byte[]>(type: "varbinary(64)", maxLength: 64, nullable: false),
                    KeyId = table.Column<byte[]>(type: "varbinary(8)", maxLength: 8, nullable: false),
                    Protection = table.Column<byte>(type: "tinyint", nullable: false),
                    Provenance = table.Column<byte>(type: "tinyint", nullable: false),
                    PredecessorKeyId = table.Column<byte[]>(type: "varbinary(8)", maxLength: 8, nullable: true),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    RegisteredAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    RegisteredByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ClientRequestId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CapturedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Firmware = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: true),
                    ReplacedKeyId = table.Column<byte[]>(type: "varbinary(8)", maxLength: 8, nullable: true),
                    RevokedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RevokedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RevokedReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CompromisedSince = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TowerIdentityKeys", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TowerIdentityKeys_Devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TowerIdentityKeys_ClientRequestId",
                table: "TowerIdentityKeys",
                column: "ClientRequestId",
                unique: true,
                filter: "[ClientRequestId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_TowerIdentityKeys_DeviceId",
                table: "TowerIdentityKeys",
                column: "DeviceId");

            migrationBuilder.CreateIndex(
                name: "IX_TowerIdentityKeys_OneActive",
                table: "TowerIdentityKeys",
                column: "DeviceId",
                unique: true,
                filter: "[Status] = 1");

            migrationBuilder.CreateIndex(
                name: "IX_TowerIdentityKeys_PublicKey",
                table: "TowerIdentityKeys",
                column: "PublicKey",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TowerIdentityKeys");

            migrationBuilder.DropColumn(
                name: "IsPlatformTechnician",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "BootCounter",
                table: "TowerReports");

            migrationBuilder.DropColumn(
                name: "NeedsReview",
                table: "TowerReports");

            migrationBuilder.DropColumn(
                name: "Signature",
                table: "TowerReports");

            migrationBuilder.DropColumn(
                name: "SignatureKeyId",
                table: "TowerReports");

            migrationBuilder.DropColumn(
                name: "SignedStatus",
                table: "TowerReports");

            migrationBuilder.DropColumn(
                name: "UptimeSeconds",
                table: "TowerReports");

            migrationBuilder.DropColumn(
                name: "Verification",
                table: "TowerReports");

            migrationBuilder.DropColumn(
                name: "ContentHash",
                table: "TowerPhones");

            migrationBuilder.DropColumn(
                name: "NeedsReview",
                table: "TowerPhones");

            migrationBuilder.DropColumn(
                name: "Signature",
                table: "TowerPhones");

            migrationBuilder.DropColumn(
                name: "SignatureKeyId",
                table: "TowerPhones");

            migrationBuilder.DropColumn(
                name: "Verification",
                table: "TowerPhones");

            migrationBuilder.DropColumn(
                name: "NeedsReview",
                table: "TowerEvents");

            migrationBuilder.DropColumn(
                name: "Signature",
                table: "TowerEvents");

            migrationBuilder.DropColumn(
                name: "SignatureKeyId",
                table: "TowerEvents");

            migrationBuilder.DropColumn(
                name: "Verification",
                table: "TowerEvents");

            migrationBuilder.DropColumn(
                name: "Verified",
                table: "LicensedEvents");

            migrationBuilder.DropColumn(
                name: "Verified",
                table: "IncidentTowers");

            migrationBuilder.DropColumn(
                name: "VerifiedLogId",
                table: "IncidentTowers");

            migrationBuilder.DropColumn(
                name: "VerifiedOffSequence",
                table: "IncidentTowers");

            migrationBuilder.DropColumn(
                name: "VerifiedOnReceivedAt",
                table: "IncidentTowers");

            migrationBuilder.DropColumn(
                name: "VerifiedOnSequence",
                table: "IncidentTowers");
        }
    }
}
