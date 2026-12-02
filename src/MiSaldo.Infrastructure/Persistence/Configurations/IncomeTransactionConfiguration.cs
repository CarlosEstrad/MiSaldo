using MiSaldo.Domain.Common;
using MiSaldo.Domain.Incomes;
using MiSaldo.Infrastructure.Persistence.Conversions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace MiSaldo.Infrastructure.Persistence.Configurations;

public sealed class IncomeTransactionConfiguration : IEntityTypeConfiguration<IncomeTransaction>
{
    public void Configure(EntityTypeBuilder<IncomeTransaction> builder)
    {
        builder.ToTable("income_transactions");
        builder.HasKey(i => i.Id);

        builder.Property(i => i.Description).HasMaxLength(256).IsRequired();
        builder.Property(i => i.Source).HasMaxLength(128).IsRequired();
        builder.Property(i => i.Status).HasConversion<string>().HasMaxLength(16);
        builder.Property(i => i.Date).HasColumnType("date");
        builder.Property(i => i.ReceivedDate).HasColumnType("date");
        builder.Property(i => i.Type).HasConversion<string>().HasMaxLength(16);
        builder.Property(i => i.Notes).HasMaxLength(MovementNotes.MaxLength);

        builder.MapMoney(i => i.Value, "value");

        builder.ToTable(t => t.HasCheckConstraint(
            "ck_income_value_positive", "value_amount > 0"));

        FinancialEntityConfig.AddUserScopedFields(builder);

        // A range of a user's incomes is read by planned date or by reception
        // date (RN-F02); the dashboard reads up to a year at once (RNF-REN-01).
        builder.HasIndex("UserId", nameof(IncomeTransaction.Date));
        builder.HasIndex("UserId", nameof(IncomeTransaction.ReceivedDate));
    }
}
