using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RiverSentry.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CommandsCarriedByPhone : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "CarriedAt",
                table: "RemoteCommands",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CarriedByUserId",
                table: "RemoteCommands",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "HandedAt",
                table: "RemoteCommands",
                type: "datetime2",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CarriedAt",
                table: "RemoteCommands");

            migrationBuilder.DropColumn(
                name: "CarriedByUserId",
                table: "RemoteCommands");

            migrationBuilder.DropColumn(
                name: "HandedAt",
                table: "RemoteCommands");
        }
    }
}
