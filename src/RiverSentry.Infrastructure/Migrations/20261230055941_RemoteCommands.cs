using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RiverSentry.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RemoteCommands : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte>(
                name: "RemoteDisable",
                table: "Devices",
                type: "tinyint",
                nullable: false,
                defaultValue: (byte)0);

            migrationBuilder.AddColumn<DateTime>(
                name: "RemoteDisableConfirmedAt",
                table: "Devices",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "RemoteDisabledUntil",
                table: "Devices",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "RemoteCommands",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ScopeId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Action = table.Column<byte>(type: "tinyint", nullable: false),
                    Stage = table.Column<byte>(type: "tinyint", nullable: false),
                    ReasonCode = table.Column<byte>(type: "tinyint", nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Parameter = table.Column<byte>(type: "tinyint", nullable: false),
                    Incidents = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Drill = table.Column<bool>(type: "bit", nullable: false),
                    RequestedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Node = table.Column<long>(type: "bigint", nullable: false),
                    KeyId = table.Column<byte[]>(type: "varbinary(8)", maxLength: 8, nullable: false),
                    Number = table.Column<long>(type: "bigint", nullable: false),
                    PermanentSignature = table.Column<byte[]>(type: "varbinary(64)", maxLength: 64, nullable: true),
                    PermanentCertificate = table.Column<byte[]>(type: "varbinary(134)", maxLength: 134, nullable: true),
                    Frame = table.Column<byte[]>(type: "varbinary(161)", maxLength: 161, nullable: true),
                    FrameBoot = table.Column<long>(type: "bigint", nullable: false),
                    FrameDeadline = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<byte>(type: "tinyint", nullable: false),
                    SentAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    SentViaDeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Result = table.Column<byte>(type: "tinyint", nullable: true),
                    AnsweredAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RemoteCommands", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RemoteCommands_Devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RemoteEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CommandId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    At = table.Column<DateTime>(type: "datetime2", nullable: false),
                    What = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Detail = table.Column<string>(type: "nvarchar(600)", maxLength: 600, nullable: true),
                    ByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RemoteEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RemoteEvents_Devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RemoteFreezes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    Frozen = table.Column<bool>(type: "bit", nullable: false),
                    ByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    At = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RemoteFreezes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RemoteTowerStates",
                columns: table => new
                {
                    DeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    KeyId = table.Column<byte[]>(type: "varbinary(8)", maxLength: 8, nullable: false),
                    Boot = table.Column<long>(type: "bigint", nullable: false),
                    Uptime = table.Column<long>(type: "bigint", nullable: false),
                    ReportedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    DisableMark = table.Column<long>(type: "bigint", nullable: false),
                    AlarmMark = table.Column<long>(type: "bigint", nullable: false),
                    CommandSerial = table.Column<int>(type: "int", nullable: false),
                    PermanentSerial = table.Column<int>(type: "int", nullable: false),
                    PermanentPending = table.Column<bool>(type: "bit", nullable: false),
                    StoreFault = table.Column<bool>(type: "bit", nullable: false),
                    BadSignatures = table.Column<int>(type: "int", nullable: false),
                    PolledAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RemoteTowerStates", x => x.DeviceId);
                    table.ForeignKey(
                        name: "FK_RemoteTowerStates_Devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RemoteCommands_DeviceId_Number",
                table: "RemoteCommands",
                columns: new[] { "DeviceId", "Number" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RemoteCommands_RequestedByUserId_RequestedAt",
                table: "RemoteCommands",
                columns: new[] { "RequestedByUserId", "RequestedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_RemoteCommands_Status",
                table: "RemoteCommands",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_RemoteEvents_DeviceId_At",
                table: "RemoteEvents",
                columns: new[] { "DeviceId", "At" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RemoteCommands");

            migrationBuilder.DropTable(
                name: "RemoteEvents");

            migrationBuilder.DropTable(
                name: "RemoteFreezes");

            migrationBuilder.DropTable(
                name: "RemoteTowerStates");

            migrationBuilder.DropColumn(
                name: "RemoteDisable",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "RemoteDisableConfirmedAt",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "RemoteDisabledUntil",
                table: "Devices");
        }
    }
}
