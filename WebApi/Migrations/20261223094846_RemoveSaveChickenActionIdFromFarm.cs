using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WebApi.Migrations
{
    /// <inheritdoc />
    public partial class RemoveSaveChickenActionIdFromFarm : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Farms_SaveChickenActions_SaveChickenActionId",
                table: "Farms");

            migrationBuilder.DropIndex(
                name: "IX_Farms_SaveChickenActionId",
                table: "Farms");

            migrationBuilder.DropColumn(
                name: "SaveChickenActionId",
                table: "Farms");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SaveChickenActionId",
                table: "Farms",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Farms_SaveChickenActionId",
                table: "Farms",
                column: "SaveChickenActionId");

            migrationBuilder.AddForeignKey(
                name: "FK_Farms_SaveChickenActions_SaveChickenActionId",
                table: "Farms",
                column: "SaveChickenActionId",
                principalTable: "SaveChickenActions",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }
    }
}
