using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RiverSentry.Infrastructure.Data;

#nullable disable

namespace RiverSentry.Infrastructure.Migrations
{
    [DbContext(typeof(RiverSentryDbContext))]
    [Migration("20260517120000_AddDeviceCommunicationCheck")]
    /// <inheritdoc />
    public partial class AddDeviceCommunicationCheck : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "LastCommunicationCheckAt",
                table: "Devices",
                type: "datetime2",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LastCommunicationCheckAt",
                table: "Devices");
        }
    }
}