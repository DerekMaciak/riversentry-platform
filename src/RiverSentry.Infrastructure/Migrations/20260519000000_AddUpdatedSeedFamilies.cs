using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RiverSentry.Infrastructure.Data;

#nullable disable

namespace RiverSentry.Infrastructure.Migrations
{
    [DbContext(typeof(RiverSentryDbContext))]
    [Migration("20260519000000_AddUpdatedSeedFamilies")]
    /// <inheritdoc />
    public partial class AddUpdatedSeedFamilies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [Families] WHERE [Id] = '11111111-1111-1111-1111-111111111113')
    INSERT INTO [Families] ([Id], [CreatedAt], [Description], [IsActive], [Name]) VALUES ('11111111-1111-1111-1111-111111111113', '2024-02-01T00:00:00.0000000', N'River Inn location', 1, N'River Inn');
IF NOT EXISTS (SELECT 1 FROM [Families] WHERE [Id] = '11111111-1111-1111-1111-111111111114')
    INSERT INTO [Families] ([Id], [CreatedAt], [Description], [IsActive], [Name]) VALUES ('11111111-1111-1111-1111-111111111114', '2024-02-01T00:00:00.0000000', N'Vista Camps location', 1, N'Vista Camps');
IF NOT EXISTS (SELECT 1 FROM [Families] WHERE [Id] = '11111111-1111-1111-1111-111111111115')
    INSERT INTO [Families] ([Id], [CreatedAt], [Description], [IsActive], [Name]) VALUES ('11111111-1111-1111-1111-111111111115', '2024-02-01T00:00:00.0000000', N'Criders Rodeo and Dancehall location', 1, N'Criders Rodeo and Dancehall');
IF NOT EXISTS (SELECT 1 FROM [Families] WHERE [Id] = '11111111-1111-1111-1111-111111111116')
    INSERT INTO [Families] ([Id], [CreatedAt], [Description], [IsActive], [Name]) VALUES ('11111111-1111-1111-1111-111111111116', '2024-02-01T00:00:00.0000000', N'Cypress Point location', 1, N'Cypress Point');
IF NOT EXISTS (SELECT 1 FROM [Families] WHERE [Id] = '11111111-1111-1111-1111-111111111117')
    INSERT INTO [Families] ([Id], [CreatedAt], [Description], [IsActive], [Name]) VALUES ('11111111-1111-1111-1111-111111111117', '2024-02-01T00:00:00.0000000', N'Camp La Junta location', 1, N'Camp La Junta');
IF NOT EXISTS (SELECT 1 FROM [Families] WHERE [Id] = '11111111-1111-1111-1111-111111111118')
    INSERT INTO [Families] ([Id], [CreatedAt], [Description], [IsActive], [Name]) VALUES ('11111111-1111-1111-1111-111111111118', '2024-02-01T00:00:00.0000000', N'Camp Mystic Connection location', 1, N'Camp Mystic Connection');
IF NOT EXISTS (SELECT 1 FROM [Families] WHERE [Id] = '11111111-1111-1111-1111-111111111119')
    INSERT INTO [Families] ([Id], [CreatedAt], [Description], [IsActive], [Name]) VALUES ('11111111-1111-1111-1111-111111111119', '2024-02-01T00:00:00.0000000', N'Waltonia location', 1, N'Waltonia');
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
DELETE FROM [Families] WHERE [Id] IN (
    '11111111-1111-1111-1111-111111111113',
    '11111111-1111-1111-1111-111111111114',
    '11111111-1111-1111-1111-111111111115',
    '11111111-1111-1111-1111-111111111116',
    '11111111-1111-1111-1111-111111111117',
    '11111111-1111-1111-1111-111111111118',
    '11111111-1111-1111-1111-111111111119'
);
");
        }
    }
}