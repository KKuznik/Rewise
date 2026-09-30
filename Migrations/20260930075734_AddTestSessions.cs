using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace rewise.Migrations
{
    /// <inheritdoc />
    public partial class AddTestSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "test_sessions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    article_id = table.Column<Guid>(type: "uuid", nullable: true),
                    is_post_add = table.Column<bool>(type: "boolean", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_test_sessions", x => x.id);
                    table.ForeignKey(
                        name: "fk_test_sessions_articles_article_id",
                        column: x => x.article_id,
                        principalTable: "articles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_test_sessions_asp_net_users_account_id",
                        column: x => x.account_id,
                        principalTable: "asp_net_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "test_session_questions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    test_session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    question_id = table.Column<Guid>(type: "uuid", nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_test_session_questions", x => x.id);
                    table.UniqueConstraint("ak_test_session_questions_test_session_id_question_id", x => new { x.test_session_id, x.question_id });
                    table.ForeignKey(
                        name: "fk_test_session_questions_asp_net_users_account_id",
                        column: x => x.account_id,
                        principalTable: "asp_net_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_test_session_questions_questions_question_id",
                        column: x => x.question_id,
                        principalTable: "questions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_test_session_questions_test_sessions_test_session_id",
                        column: x => x.test_session_id,
                        principalTable: "test_sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "answers",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    account_id = table.Column<Guid>(type: "uuid", nullable: false),
                    test_session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    question_id = table.Column<Guid>(type: "uuid", nullable: false),
                    selected_option_index = table.Column<int>(type: "integer", nullable: false),
                    is_correct = table.Column<bool>(type: "boolean", nullable: false),
                    is_post_add = table.Column<bool>(type: "boolean", nullable: false),
                    answered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_answers", x => x.id);
                    table.ForeignKey(
                        name: "fk_answers_asp_net_users_account_id",
                        column: x => x.account_id,
                        principalTable: "asp_net_users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_answers_test_session_questions_test_session_id_question_id",
                        columns: x => new { x.test_session_id, x.question_id },
                        principalTable: "test_session_questions",
                        principalColumns: new[] { "test_session_id", "question_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_answers_account_id",
                table: "answers",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ix_answers_account_id_question_id_is_post_add",
                table: "answers",
                columns: new[] { "account_id", "question_id", "is_post_add" });

            migrationBuilder.CreateIndex(
                name: "ix_answers_test_session_id_question_id",
                table: "answers",
                columns: new[] { "test_session_id", "question_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_test_session_questions_account_id",
                table: "test_session_questions",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ix_test_session_questions_question_id",
                table: "test_session_questions",
                column: "question_id");

            migrationBuilder.CreateIndex(
                name: "ix_test_session_questions_test_session_id_position",
                table: "test_session_questions",
                columns: new[] { "test_session_id", "position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_test_sessions_account_id",
                table: "test_sessions",
                column: "account_id");

            migrationBuilder.CreateIndex(
                name: "ix_test_sessions_article_id_open",
                table: "test_sessions",
                column: "article_id",
                unique: true,
                filter: "completed_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_test_sessions_article_id_post_add",
                table: "test_sessions",
                column: "article_id",
                unique: true,
                filter: "is_post_add");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "answers");

            migrationBuilder.DropTable(
                name: "test_session_questions");

            migrationBuilder.DropTable(
                name: "test_sessions");
        }
    }
}
