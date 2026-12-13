using ArturRios.Moneta.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArturRios.Moneta.Data.EntityMaps;

internal static class ChangeEntryDbMap
{
    public static void Configure(this EntityTypeBuilder<ChangeEntry> entry)
    {
        entry.ToTable("change_entry");
        entry.HasKey(x => x.Id);
        entry.Property(x => x.Actor).IsRequired();
        entry.Property(x => x.RecordKind).IsRequired().HasConversion<string>().HasMaxLength(32);
        entry.Property(x => x.RecordId).IsRequired();
        entry.Property(x => x.Before).HasColumnType("jsonb");
        entry.Property(x => x.After).HasColumnType("jsonb");
        entry.Property(x => x.At).IsRequired();
        // The history is read per seller, newest first, and filtered by kind, member and period (FR-RP-05).
        entry.HasIndex(x => new { x.SellerId, x.At });
    }
}
