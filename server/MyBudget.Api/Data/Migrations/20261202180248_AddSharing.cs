using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MyBudget.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSharing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "ImportedFromCategoryId",
                table: "Transactions",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ImportedViaJointBudgetId",
                table: "Transactions",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ImportedViaJointBudgetId",
                table: "SavingsContributions",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LedgerUserId",
                table: "SavingsContributions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ImportedFromCategoryId",
                table: "RecurringTransactions",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ImportedViaJointBudgetId",
                table: "RecurringTransactions",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BudgetInvitations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    InviterUserId = table.Column<string>(type: "TEXT", nullable: false),
                    InviteeEmail = table.Column<string>(type: "TEXT", maxLength: 254, nullable: false),
                    TokenHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    GrantedRole = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    AcceptedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    AcceptedByUserId = table.Column<string>(type: "TEXT", nullable: true),
                    RevokedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BudgetInvitations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BudgetInvitations_AspNetUsers_InviterUserId",
                        column: x => x.InviterUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "BudgetNotifications",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    RecipientUserId = table.Column<string>(type: "TEXT", nullable: false),
                    ActorUserId = table.Column<string>(type: "TEXT", nullable: true),
                    LedgerUserId = table.Column<string>(type: "TEXT", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    CategoryId = table.Column<int>(type: "INTEGER", nullable: true),
                    CategoryName = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    Year = table.Column<int>(type: "INTEGER", nullable: true),
                    Month = table.Column<int>(type: "INTEGER", nullable: true),
                    OldMinor = table.Column<long>(type: "INTEGER", nullable: true),
                    NewMinor = table.Column<long>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    ReadAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BudgetNotifications", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BudgetNotifications_AspNetUsers_ActorUserId",
                        column: x => x.ActorUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_BudgetNotifications_AspNetUsers_LedgerUserId",
                        column: x => x.LedgerUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_BudgetNotifications_AspNetUsers_RecipientUserId",
                        column: x => x.RecipientUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "BudgetShares",
                columns: table => new
                {
                    OwnerUserId = table.Column<string>(type: "TEXT", nullable: false),
                    MemberUserId = table.Column<string>(type: "TEXT", nullable: false),
                    Role = table.Column<int>(type: "INTEGER", nullable: false),
                    GrantedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    GrantedViaInvitationId = table.Column<Guid>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BudgetShares", x => new { x.OwnerUserId, x.MemberUserId });
                    table.ForeignKey(
                        name: "FK_BudgetShares_AspNetUsers_MemberUserId",
                        column: x => x.MemberUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_BudgetShares_AspNetUsers_OwnerUserId",
                        column: x => x.OwnerUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "DebtMembers",
                columns: table => new
                {
                    DebtId = table.Column<int>(type: "INTEGER", nullable: false),
                    UserId = table.Column<string>(type: "TEXT", nullable: false),
                    Role = table.Column<int>(type: "INTEGER", nullable: false),
                    GrantedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DebtMembers", x => new { x.DebtId, x.UserId });
                    table.ForeignKey(
                        name: "FK_DebtMembers_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_DebtMembers_Debts_DebtId",
                        column: x => x.DebtId,
                        principalTable: "Debts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "JointBudgets",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    LedgerUserId = table.Column<string>(type: "TEXT", nullable: false),
                    PartnerUserId = table.Column<string>(type: "TEXT", nullable: false),
                    ProposedByUserId = table.Column<string>(type: "TEXT", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    AcceptedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JointBudgets", x => x.Id);
                    table.ForeignKey(
                        name: "FK_JointBudgets_AspNetUsers_LedgerUserId",
                        column: x => x.LedgerUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_JointBudgets_AspNetUsers_PartnerUserId",
                        column: x => x.PartnerUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_JointBudgets_AspNetUsers_ProposedByUserId",
                        column: x => x.ProposedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SavingsAccountMembers",
                columns: table => new
                {
                    SavingsAccountId = table.Column<int>(type: "INTEGER", nullable: false),
                    UserId = table.Column<string>(type: "TEXT", nullable: false),
                    Role = table.Column<int>(type: "INTEGER", nullable: false),
                    GrantedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    GrantedViaInvitationId = table.Column<Guid>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SavingsAccountMembers", x => new { x.SavingsAccountId, x.UserId });
                    table.ForeignKey(
                        name: "FK_SavingsAccountMembers_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SavingsAccountMembers_SavingsAccounts_SavingsAccountId",
                        column: x => x.SavingsAccountId,
                        principalTable: "SavingsAccounts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_ImportedFromCategoryId",
                table: "Transactions",
                column: "ImportedFromCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_ImportedViaJointBudgetId",
                table: "Transactions",
                column: "ImportedViaJointBudgetId");

            migrationBuilder.CreateIndex(
                name: "IX_SavingsContributions_ImportedViaJointBudgetId",
                table: "SavingsContributions",
                column: "ImportedViaJointBudgetId");

            migrationBuilder.CreateIndex(
                name: "IX_SavingsContributions_LedgerUserId",
                table: "SavingsContributions",
                column: "LedgerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringTransactions_ImportedFromCategoryId",
                table: "RecurringTransactions",
                column: "ImportedFromCategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_RecurringTransactions_ImportedViaJointBudgetId",
                table: "RecurringTransactions",
                column: "ImportedViaJointBudgetId");

            migrationBuilder.CreateIndex(
                name: "IX_BudgetInvitations_InviterUserId_InviteeEmail",
                table: "BudgetInvitations",
                columns: new[] { "InviterUserId", "InviteeEmail" });

            migrationBuilder.CreateIndex(
                name: "IX_BudgetInvitations_TokenHash",
                table: "BudgetInvitations",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BudgetNotifications_ActorUserId",
                table: "BudgetNotifications",
                column: "ActorUserId");

            migrationBuilder.CreateIndex(
                name: "IX_BudgetNotifications_LedgerUserId",
                table: "BudgetNotifications",
                column: "LedgerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_BudgetNotifications_RecipientUserId_ReadAt_CreatedAt",
                table: "BudgetNotifications",
                columns: new[] { "RecipientUserId", "ReadAt", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_BudgetShares_MemberUserId",
                table: "BudgetShares",
                column: "MemberUserId");

            migrationBuilder.CreateIndex(
                name: "IX_DebtMembers_UserId",
                table: "DebtMembers",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_JointBudgets_LedgerUserId",
                table: "JointBudgets",
                column: "LedgerUserId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JointBudgets_PartnerUserId",
                table: "JointBudgets",
                column: "PartnerUserId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JointBudgets_ProposedByUserId",
                table: "JointBudgets",
                column: "ProposedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SavingsAccountMembers_UserId",
                table: "SavingsAccountMembers",
                column: "UserId");

            migrationBuilder.AddForeignKey(
                name: "FK_RecurringTransactions_Categories_ImportedFromCategoryId",
                table: "RecurringTransactions",
                column: "ImportedFromCategoryId",
                principalTable: "Categories",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_SavingsContributions_AspNetUsers_LedgerUserId",
                table: "SavingsContributions",
                column: "LedgerUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Transactions_Categories_ImportedFromCategoryId",
                table: "Transactions",
                column: "ImportedFromCategoryId",
                principalTable: "Categories",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_RecurringTransactions_Categories_ImportedFromCategoryId",
                table: "RecurringTransactions");

            migrationBuilder.DropForeignKey(
                name: "FK_SavingsContributions_AspNetUsers_LedgerUserId",
                table: "SavingsContributions");

            migrationBuilder.DropForeignKey(
                name: "FK_Transactions_Categories_ImportedFromCategoryId",
                table: "Transactions");

            migrationBuilder.DropTable(
                name: "BudgetInvitations");

            migrationBuilder.DropTable(
                name: "BudgetNotifications");

            migrationBuilder.DropTable(
                name: "BudgetShares");

            migrationBuilder.DropTable(
                name: "DebtMembers");

            migrationBuilder.DropTable(
                name: "JointBudgets");

            migrationBuilder.DropTable(
                name: "SavingsAccountMembers");

            migrationBuilder.DropIndex(
                name: "IX_Transactions_ImportedFromCategoryId",
                table: "Transactions");

            migrationBuilder.DropIndex(
                name: "IX_Transactions_ImportedViaJointBudgetId",
                table: "Transactions");

            migrationBuilder.DropIndex(
                name: "IX_SavingsContributions_ImportedViaJointBudgetId",
                table: "SavingsContributions");

            migrationBuilder.DropIndex(
                name: "IX_SavingsContributions_LedgerUserId",
                table: "SavingsContributions");

            migrationBuilder.DropIndex(
                name: "IX_RecurringTransactions_ImportedFromCategoryId",
                table: "RecurringTransactions");

            migrationBuilder.DropIndex(
                name: "IX_RecurringTransactions_ImportedViaJointBudgetId",
                table: "RecurringTransactions");

            migrationBuilder.DropColumn(
                name: "ImportedFromCategoryId",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "ImportedViaJointBudgetId",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "ImportedViaJointBudgetId",
                table: "SavingsContributions");

            migrationBuilder.DropColumn(
                name: "LedgerUserId",
                table: "SavingsContributions");

            migrationBuilder.DropColumn(
                name: "ImportedFromCategoryId",
                table: "RecurringTransactions");

            migrationBuilder.DropColumn(
                name: "ImportedViaJointBudgetId",
                table: "RecurringTransactions");
        }
    }
}
