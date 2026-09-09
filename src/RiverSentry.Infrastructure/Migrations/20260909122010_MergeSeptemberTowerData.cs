using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RiverSentry.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MergeSeptemberTowerData : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "Families",
                columns: new[] { "Id", "Address", "ContactEmail", "ContactPhone", "CreatedAt", "Description", "IsActive", "LogoUrl", "Name", "WebsiteUrl" },
                values: new object[] { new Guid("11111111-1111-1111-1111-111111111128"), null, null, null, new DateTime(2024, 2, 1, 0, 0, 0, 0, DateTimeKind.Utc), "Big Springs Youth Ranch location", true, null, "Big Springs Youth Ranch", null });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "Families",
                keyColumn: "Id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111128"));
        }
    }
}
