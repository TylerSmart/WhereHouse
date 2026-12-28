using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace App.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPhase14ThumbnailsPinsDismissalsAndBarcodeCache : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CoverThumbnailRelativePath",
                table: "LocationNodes",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true
            );

            migrationBuilder.AddColumn<double>(
                name: "MapPinX",
                table: "LocationNodes",
                type: "float",
                nullable: true
            );

            migrationBuilder.AddColumn<double>(
                name: "MapPinY",
                table: "LocationNodes",
                type: "float",
                nullable: true
            );

            migrationBuilder.AddColumn<string>(
                name: "ThumbnailContentType",
                table: "ItemAttachments",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true
            );

            migrationBuilder.AddColumn<string>(
                name: "ThumbnailRelativePath",
                table: "ItemAttachments",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true
            );

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReturnWindowAlertDismissedAt",
                table: "InventoryItems",
                type: "datetimeoffset",
                nullable: true
            );

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "WarrantyAlertDismissedAt",
                table: "InventoryItems",
                type: "datetimeoffset",
                nullable: true
            );

            migrationBuilder.CreateTable(
                name: "CachedBarcodeProducts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    NormalizedBarcode = table.Column<string>(
                        type: "nvarchar(64)",
                        maxLength: 64,
                        nullable: false
                    ),
                    Source = table.Column<string>(
                        type: "nvarchar(64)",
                        maxLength: 64,
                        nullable: false
                    ),
                    Name = table.Column<string>(
                        type: "nvarchar(200)",
                        maxLength: 200,
                        nullable: false
                    ),
                    Brand = table.Column<string>(
                        type: "nvarchar(100)",
                        maxLength: 100,
                        nullable: true
                    ),
                    ModelNumber = table.Column<string>(
                        type: "nvarchar(100)",
                        maxLength: 100,
                        nullable: true
                    ),
                    Description = table.Column<string>(
                        type: "nvarchar(2000)",
                        maxLength: 2000,
                        nullable: true
                    ),
                    SuggestedCategoryName = table.Column<string>(
                        type: "nvarchar(120)",
                        maxLength: 120,
                        nullable: true
                    ),
                    SuggestedItemType = table.Column<int>(type: "int", nullable: false),
                    SuggestedUnit = table.Column<string>(
                        type: "nvarchar(32)",
                        maxLength: 32,
                        nullable: true
                    ),
                    ThumbnailUrl = table.Column<string>(
                        type: "nvarchar(1000)",
                        maxLength: 1000,
                        nullable: true
                    ),
                    CachedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    ExpiresAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    CreatedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    CreatedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                    ModifiedAt = table.Column<DateTimeOffset>(
                        type: "datetimeoffset",
                        nullable: false
                    ),
                    ModifiedBy = table.Column<string>(
                        type: "nvarchar(256)",
                        maxLength: 256,
                        nullable: false
                    ),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CachedBarcodeProducts", x => x.Id);
                }
            );

            migrationBuilder.CreateIndex(
                name: "IX_CachedBarcodeProducts_ExpiresAt",
                table: "CachedBarcodeProducts",
                column: "ExpiresAt"
            );

            migrationBuilder.CreateIndex(
                name: "IX_CachedBarcodeProducts_NormalizedBarcode",
                table: "CachedBarcodeProducts",
                column: "NormalizedBarcode",
                unique: true
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "CachedBarcodeProducts");

            migrationBuilder.DropColumn(name: "CoverThumbnailRelativePath", table: "LocationNodes");

            migrationBuilder.DropColumn(name: "MapPinX", table: "LocationNodes");

            migrationBuilder.DropColumn(name: "MapPinY", table: "LocationNodes");

            migrationBuilder.DropColumn(name: "ThumbnailContentType", table: "ItemAttachments");

            migrationBuilder.DropColumn(name: "ThumbnailRelativePath", table: "ItemAttachments");

            migrationBuilder.DropColumn(
                name: "ReturnWindowAlertDismissedAt",
                table: "InventoryItems"
            );

            migrationBuilder.DropColumn(name: "WarrantyAlertDismissedAt", table: "InventoryItems");
        }
    }
}
