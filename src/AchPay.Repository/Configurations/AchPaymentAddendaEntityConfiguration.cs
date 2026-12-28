using AchPay.Repository.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AchPay.Repository.Configurations;

internal sealed class AchPaymentAddendaEntityConfiguration : AuditableEntityTypeConfiguration<AchPaymentAddendaEntity>
{
    private const string ActiveFilter = "[RemovedAt] IS NULL";

    protected override string TableName => "AchPaymentAddenda";

    protected override void ConfigureTableConstraints(TableBuilder<AchPaymentAddendaEntity> table)
    {
        table.HasCheckConstraint(
            "CK_AchPaymentAddenda_SequenceNumber",
            "[SequenceNumber] BETWEEN 1 AND 9999");

        table.HasCheckConstraint(
            "CK_AchPaymentAddenda_AddendaTypeCode",
            "[AddendaTypeCode] = N'05'");

        table.HasCheckConstraint(
            "CK_AchPaymentAddenda_PaymentRelatedInfo",
            "LEN(LTRIM(RTRIM([PaymentRelatedInformation]))) > 0");
    }

    protected override void ConfigureEntity(EntityTypeBuilder<AchPaymentAddendaEntity> builder)
    {
        builder.Property(e => e.AchPaymentId)
            .IsRequired();

        builder.Property(e => e.SequenceNumber)
            .IsRequired();

        builder.Property(e => e.AddendaTypeCode)
            .HasColumnType($"nvarchar({PersistenceConstants.AddendaTypeCodeLength})")
            .HasMaxLength(PersistenceConstants.AddendaTypeCodeLength)
            .IsRequired();

        builder.Property(e => e.PaymentRelatedInformation)
            .HasColumnType($"nvarchar({PersistenceConstants.MaxPaymentRelatedInformationLength})")
            .HasMaxLength(PersistenceConstants.MaxPaymentRelatedInformationLength)
            .IsRequired();

        builder.HasOne<AchPaymentEntity>()
            .WithMany()
            .HasForeignKey(e => e.AchPaymentId)
            .OnDelete(DeleteBehavior.Restrict)
            .HasConstraintName("FK_AchPaymentAddenda_AchPayment");

        builder.HasIndex(e => new { e.AchPaymentId, e.SequenceNumber })
            .HasDatabaseName("UQ_AchPaymentAddenda_AchPaymentId_SequenceNumber_Active")
            .IsUnique()
            .HasFilter(ActiveFilter);
    }
}
