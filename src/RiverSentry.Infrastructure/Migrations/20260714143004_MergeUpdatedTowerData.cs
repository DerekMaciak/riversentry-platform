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
                values: new object[] { "Camp Mystic location", "Camp Mystic" });

            migrationBuilder.InsertData(
                table: "Families",
                columns: new[] { "Id", "Address", "ContactEmail", "ContactPhone", "CreatedAt", "Description", "IsActive", "LogoUrl", "Name", "WebsiteUrl" },
                values: new object[,]
                {
                    { new Guid("11111111-1111-1111-1111-111111111120"), null, null, null, new DateTime(2024, 2, 1, 0, 0, 0, 0, DateTimeKind.Utc), "Johnston Residence location", true, null, "Johnston Residence", null },
                    { new Guid("11111111-1111-1111-1111-111111111121"), null, null, null, new DateTime(2024, 2, 1, 0, 0, 0, 0, DateTimeKind.Utc), "Casa Bonita location", true, null, "Casa Bonita", null },
                    { new Guid("11111111-1111-1111-1111-111111111122"), null, null, null, new DateTime(2024, 2, 1, 0, 0, 0, 0, DateTimeKind.Utc), "Pawnee Path Tower location", true, null, "Pawnee Path Tower", null },
                    { new Guid("11111111-1111-1111-1111-111111111123"), null, null, null, new DateTime(2024, 2, 1, 0, 0, 0, 0, DateTimeKind.Utc), "El Tambo Torre location", true, null, "El Tambo Torre", null },
                    { new Guid("11111111-1111-1111-1111-111111111124"), null, null, null, new DateTime(2024, 2, 1, 0, 0, 0, 0, DateTimeKind.Utc), "Sherman Mills Neighborhood location", true, null, "Sherman Mills Neighborhood", null },
                    { new Guid("11111111-1111-1111-1111-111111111125"), null, null, null, new DateTime(2024, 2, 1, 0, 0, 0, 0, DateTimeKind.Utc), "Texas Lions Camp location", true, null, "Texas Lions Camp", null },
                    { new Guid("11111111-1111-1111-1111-111111111126"), null, null, null, new DateTime(2024, 2, 1, 0, 0, 0, 0, DateTimeKind.Utc), "Hope House location", true, null, "Hope House", null }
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
                values: new object[] { "Camp Mystic Connection location", "Camp Mystic Connection" });
        }
    }
}
