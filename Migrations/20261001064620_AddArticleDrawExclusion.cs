using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace rewise.Migrations
{
    /// <inheritdoc />
    public partial class AddArticleDrawExclusion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "excluded_from_draw_at",
                table: "articles",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "excluded_from_draw_at",
                table: "articles");
        }
    }
}
