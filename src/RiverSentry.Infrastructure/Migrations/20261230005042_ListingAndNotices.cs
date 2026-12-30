using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RiverSentry.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ListingAndNotices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ReportsState",
                table: "ProductTypes",
                type: "bit",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "GrandfatheredAt",
                table: "Devices",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "RegisteredAt",
                table: "Devices",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AdminNoticeAcknowledgements",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    NoticeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    At = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdminNoticeAcknowledgements", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AdminNotices",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    At = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    DeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TowerName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    PermanentId = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    KeyId = table.Column<string>(type: "nvarchar(16)", maxLength: 16, nullable: false),
                    ByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdminNotices", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AdminNoticeAcknowledgements_NoticeId_UserId",
                table: "AdminNoticeAcknowledgements",
                columns: new[] { "NoticeId", "UserId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AdminNotices_At",
                table: "AdminNotices",
                column: "At");

            // RS-1A has no software: its towers are armed and nothing else.
            migrationBuilder.Sql("UPDATE ProductTypes SET ReportsState = 0 WHERE Code = 'RS-1A';");
            // Every tower that exists now was listed before registration was required, and stays listed.
            migrationBuilder.Sql("UPDATE Devices SET GrandfatheredAt = SYSUTCDATETIME() WHERE IsSimulated = 0;");
            migrationBuilder.Sql(
                "UPDATE d SET RegisteredAt = k.First FROM Devices d JOIN "
                + "(SELECT DeviceId, MIN(RegisteredAt) AS First FROM TowerIdentityKeys GROUP BY DeviceId) k "
                + "ON k.DeviceId = d.Id;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AdminNoticeAcknowledgements");

            migrationBuilder.DropTable(
                name: "AdminNotices");

            migrationBuilder.DropColumn(
                name: "ReportsState",
                table: "ProductTypes");

            migrationBuilder.DropColumn(
                name: "GrandfatheredAt",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "RegisteredAt",
                table: "Devices");
        }
    }
}
