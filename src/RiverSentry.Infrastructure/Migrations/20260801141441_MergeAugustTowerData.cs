using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RiverSentry.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MergeAugustTowerData : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "Families",
                keyColumn: "Id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111120"));

            migrationBuilder.UpdateData(
                table: "Families",
                keyColumn: "Id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111123"),
                columns: new[] { "Description", "Name" },
                values: new object[] { "El Farolito location", "El Farolito" });

            migrationBuilder.InsertData(
                table: "Families",
                columns: new[] { "Id", "Address", "ContactEmail", "ContactPhone", "CreatedAt", "Description", "IsActive", "LogoUrl", "Name", "WebsiteUrl" },
                values: new object[] { new Guid("11111111-1111-1111-1111-111111111127"), null, null, null, new DateTime(2024, 2, 1, 0, 0, 0, 0, DateTimeKind.Utc), "Sandy Creek location", true, null, "Sandy Creek", null });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "Families",
                keyColumn: "Id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111127"));

            migrationBuilder.UpdateData(
                table: "Families",
                keyColumn: "Id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111123"),
                columns: new[] { "Description", "Name" },
                values: new object[] { "El Farolito Torre location", "El Farolito Torre" });

            migrationBuilder.InsertData(
                table: "Families",
                columns: new[] { "Id", "Address", "ContactEmail", "ContactPhone", "CreatedAt", "Description", "IsActive", "LogoUrl", "Name", "WebsiteUrl" },
                values: new object[] { new Guid("11111111-1111-1111-1111-111111111120"), null, null, null, new DateTime(2024, 2, 1, 0, 0, 0, 0, DateTimeKind.Utc), "Maplewink Residence location", true, null, "Maplewink Residence", null });
        }
    }
}
