using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace RiverSentry.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MergeUpdatedTowerData : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "Families",
                keyColumn: "Id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111118"),
                columns: new[] { "Description", "Name" },
                values: new object[] { "Camp Amberlight location", "Camp Amberlight" });

            migrationBuilder.InsertData(
                table: "Families",
                columns: new[] { "Id", "Address", "ContactEmail", "ContactPhone", "CreatedAt", "Description", "IsActive", "LogoUrl", "Name", "WebsiteUrl" },
                values: new object[,]
                {
                    { new Guid("11111111-1111-1111-1111-111111111120"), null, null, null, new DateTime(2024, 2, 1, 0, 0, 0, 0, DateTimeKind.Utc), "Maplewink Residence location", true, null, "Maplewink Residence", null },
                    { new Guid("11111111-1111-1111-1111-111111111121"), null, null, null, new DateTime(2024, 2, 1, 0, 0, 0, 0, DateTimeKind.Utc), "Casa Luneta location", true, null, "Casa Luneta", null },
                    { new Guid("11111111-1111-1111-1111-111111111122"), null, null, null, new DateTime(2024, 2, 1, 0, 0, 0, 0, DateTimeKind.Utc), "Quail Path Tower location", true, null, "Quail Path Tower", null },
                    { new Guid("11111111-1111-1111-1111-111111111123"), null, null, null, new DateTime(2024, 2, 1, 0, 0, 0, 0, DateTimeKind.Utc), "El Farolito Torre location", true, null, "El Farolito Torre", null },
                    { new Guid("11111111-1111-1111-1111-111111111124"), null, null, null, new DateTime(2024, 2, 1, 0, 0, 0, 0, DateTimeKind.Utc), "Cobblewren Neighborhood location", true, null, "Cobblewren Neighborhood", null },
                    { new Guid("11111111-1111-1111-1111-111111111125"), null, null, null, new DateTime(2024, 2, 1, 0, 0, 0, 0, DateTimeKind.Utc), "Camp Sunpetal location", true, null, "Camp Sunpetal", null },
                    { new Guid("11111111-1111-1111-1111-111111111126"), null, null, null, new DateTime(2024, 2, 1, 0, 0, 0, 0, DateTimeKind.Utc), "Kindle House location", true, null, "Kindle House", null }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "Families",
                keyColumn: "Id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111120"));

            migrationBuilder.DeleteData(
                table: "Families",
                keyColumn: "Id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111121"));

            migrationBuilder.DeleteData(
                table: "Families",
                keyColumn: "Id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111122"));

            migrationBuilder.DeleteData(
                table: "Families",
                keyColumn: "Id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111123"));

            migrationBuilder.DeleteData(
                table: "Families",
                keyColumn: "Id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111124"));

            migrationBuilder.DeleteData(
                table: "Families",
                keyColumn: "Id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111125"));

            migrationBuilder.DeleteData(
                table: "Families",
                keyColumn: "Id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111126"));

            migrationBuilder.UpdateData(
                table: "Families",
                keyColumn: "Id",
                keyValue: new Guid("11111111-1111-1111-1111-111111111118"),
                columns: new[] { "Description", "Name" },
                values: new object[] { "Camp Amberlight Connection location", "Camp Amberlight Connection" });
        }
    }
}
