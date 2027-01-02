using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BudgetPlan.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSavingsGoal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "SavingsGoalPercent",
                table: "AspNetUsers",
                type: "INTEGER",
                nullable: false,
                defaultValue: 20);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "SavingsGoalPercent",
                table: "AspNetUsers");
        }
    }
}
