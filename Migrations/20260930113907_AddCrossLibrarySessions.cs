using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace rewise.Migrations
{
    /// <inheritdoc />
    public partial class AddCrossLibrarySessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_test_sessions_account_id_open_session",
                table: "test_sessions",
                column: "account_id",
                unique: true,
                filter: "article_id IS NULL AND completed_at IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_test_sessions_session_not_post_add",
                table: "test_sessions",
                sql: "article_id IS NOT NULL OR NOT is_post_add");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_test_sessions_account_id_open_session",
                table: "test_sessions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_test_sessions_session_not_post_add",
                table: "test_sessions");
        }
    }
}
