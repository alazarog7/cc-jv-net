using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Judge.Api.Data.Migrations;

/// <inheritdoc />
public partial class _20270101041447_Initial : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Problems",
            columns: table => new
            {
                Code = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false, collation: "NOCASE"),
                Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                NextIoNumber = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Problems", x => x.Code);
            });

        migrationBuilder.CreateTable(
            name: "ProblemIos",
            columns: table => new
            {
                ProblemCode = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false, collation: "NOCASE"),
                Number = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProblemIos", x => new { x.ProblemCode, x.Number });
                table.ForeignKey(
                    name: "FK_ProblemIos_Problems_ProblemCode",
                    column: x => x.ProblemCode,
                    principalTable: "Problems",
                    principalColumn: "Code",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ProblemIos");

        migrationBuilder.DropTable(
            name: "Problems");
    }
}
