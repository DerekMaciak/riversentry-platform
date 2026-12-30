using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RiverSentry.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FollowLists : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FollowLists",
                columns: table => new
                {
                    FamilyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ListVersion = table.Column<long>(type: "bigint", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FollowLists", x => x.FamilyId);
                    table.ForeignKey(
                        name: "FK_FollowLists_Families_FamilyId",
                        column: x => x.FamilyId,
                        principalTable: "Families",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FollowTowerStates",
                columns: table => new
                {
                    DeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    KeyId = table.Column<byte[]>(type: "varbinary(8)", maxLength: 8, nullable: false),
                    Boot = table.Column<long>(type: "bigint", nullable: false),
                    Uptime = table.Column<long>(type: "bigint", nullable: false),
                    ReportedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Origin = table.Column<byte>(type: "tinyint", nullable: false),
                    AcceptedVersion = table.Column<long>(type: "bigint", nullable: false),
                    Result = table.Column<byte>(type: "tinyint", nullable: false),
                    Digest = table.Column<byte[]>(type: "varbinary(32)", maxLength: 32, nullable: false),
                    Count = table.Column<int>(type: "int", nullable: false),
                    EntriesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    StagingVersion = table.Column<long>(type: "bigint", nullable: false),
                    StagingNext = table.Column<int>(type: "int", nullable: false),
                    CarriedVersion = table.Column<long>(type: "bigint", nullable: false),
                    CarriedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    HandedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    FieldEntriesJson = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    FieldChangedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    FieldByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReplaceDigest = table.Column<byte[]>(type: "varbinary(32)", maxLength: 32, nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FollowTowerStates", x => x.DeviceId);
                    table.ForeignKey(
                        name: "FK_FollowTowerStates_Devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FollowEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FamilyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SourceDeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Node = table.Column<long>(type: "bigint", nullable: false),
                    PublicKey = table.Column<byte[]>(type: "varbinary(64)", maxLength: 64, nullable: false),
                    KeyId = table.Column<byte[]>(type: "varbinary(8)", maxLength: 8, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Label = table.Column<string>(type: "nvarchar(15)", maxLength: 15, nullable: false),
                    AddedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    AddedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PathConfirmedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PathConfirmedByDeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    NoAnswerAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FollowEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FollowEntries_FollowLists_FamilyId",
                        column: x => x.FamilyId,
                        principalTable: "FollowLists",
                        principalColumn: "FamilyId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_FollowEntries_FamilyId_SourceDeviceId",
                table: "FollowEntries",
                columns: new[] { "FamilyId", "SourceDeviceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FollowEntries_SourceDeviceId",
                table: "FollowEntries",
                column: "SourceDeviceId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FollowEntries");

            migrationBuilder.DropTable(
                name: "FollowTowerStates");

            migrationBuilder.DropTable(
                name: "FollowLists");
        }
    }
}
