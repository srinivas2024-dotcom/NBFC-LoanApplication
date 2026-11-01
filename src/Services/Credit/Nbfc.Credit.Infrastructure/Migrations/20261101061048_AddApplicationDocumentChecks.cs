using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Nbfc.Credit.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddApplicationDocumentChecks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "application_document_checks",
                columns: table => new
                {
                    application_id = table.Column<Guid>(type: "uuid", nullable: false),
                    all_required_verified = table.Column<bool>(type: "boolean", nullable: false),
                    verified_count = table.Column<int>(type: "integer", nullable: false),
                    required_count = table.Column<int>(type: "integer", nullable: false),
                    as_of = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_application_document_checks", x => x.application_id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "application_document_checks");
        }
    }
}
