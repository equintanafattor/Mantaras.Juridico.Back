using Mantaras.Juridico.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Mantaras.Juridico.Infrastructure.Persistence.Configurations;

public sealed class EnvioCobroExpedienteConfiguration
    : IEntityTypeConfiguration<EnvioCobroExpediente>
{
    public const int PlazoMaximo = 3650;

    public void Configure(EntityTypeBuilder<EnvioCobroExpediente> builder)
    {
        builder.ToTable(
            "EnviosCobroExpedientes",
            tableBuilder =>
            {
                tableBuilder.HasCheckConstraint(
                    "CK_EnviosCobroExpedientes_Retiro",
                    "num_nonnulls(\"FechaRetiro\", \"UsuarioRetiro\") IN (0, 2)"
                );
                tableBuilder.HasCheckConstraint(
                    "CK_EnviosCobroExpedientes_Anulacion",
                    "num_nonnulls(\"FechaAnulacion\", \"UsuarioAnulacion\") IN (0, 2)"
                    + " AND (\"MotivoAnulacion\" IS NULL OR \"FechaAnulacion\" IS NOT NULL)"
                );
                // Un envío retirado no se anula, y uno anulado no se retira.
                tableBuilder.HasCheckConstraint(
                    "CK_EnviosCobroExpedientes_AnuladoORetirado",
                    "num_nonnulls(\"FechaAnulacion\", \"FechaRetiro\") <= 1"
                );
                // Plazo completo o ninguno (históricos: «Plazo no registrado»).
                tableBuilder.HasCheckConstraint(
                    "CK_EnviosCobroExpedientes_Plazo",
                    "num_nonnulls(\"PlazoCantidad\", \"PlazoTipoDias\") IN (0, 2)"
                    + $" AND (\"PlazoCantidad\" IS NULL OR \"PlazoCantidad\" BETWEEN 1 AND {PlazoMaximo})"
                    + " AND (\"PlazoTipoDias\" IS NULL OR \"PlazoTipoDias\" IN (1, 2))"
                );
            }
        );

        builder.HasKey(x => x.EnvioCobroExpedienteId);
        builder.Property(x => x.EnvioCobroExpedienteId).ValueGeneratedOnAdd();
        builder.Property(x => x.TipoDocumento).HasConversion<int>().IsRequired();
        builder.Property(x => x.FechaEnvio).HasColumnType("date").IsRequired();
        builder.Property(x => x.PlazoTipoDias).HasConversion<int?>();
        builder.Property(x => x.ClaveSolicitud).HasMaxLength(100);
        builder.Property(x => x.UsuarioRetiro).HasMaxLength(100);
        builder.Property(x => x.UsuarioAnulacion).HasMaxLength(100);
        builder.Property(x => x.MotivoAnulacion).HasMaxLength(500);
        builder.Property(x => x.FechaCreacion).IsRequired();
        builder.Property(x => x.UsuarioCreacion).HasMaxLength(100);
        builder.Property(x => x.UsuarioModificacion).HasMaxLength(100);
        builder.Property(x => x.Activo).HasDefaultValue(true).IsRequired();
        builder.Ignore(x => x.Vigente);
        builder.Ignore(x => x.Estado);

        // Varios envíos por judicial y por administrativo: cada uno con su seguimiento.
        builder.HasIndex(x => x.ExpedienteId);
        builder.HasIndex(x => x.CasoId);
        builder
            .HasIndex(x => new { x.CasoId, x.ClaveSolicitud })
            .IsUnique()
            .HasFilter("\"ClaveSolicitud\" IS NOT NULL");
        builder.HasIndex(x => x.AgendaGeneracionReglaId).IsUnique();

        builder
            .HasOne(x => x.Caso)
            .WithMany(x => x.EnviosCobro)
            .HasForeignKey(x => x.CasoId)
            .OnDelete(DeleteBehavior.Restrict);

        builder
            .HasOne(x => x.Expediente)
            .WithMany(x => x.EnviosCobro)
            .HasForeignKey(x => x.ExpedienteId)
            .OnDelete(DeleteBehavior.Restrict);

        builder
            .HasOne(x => x.AgendaGeneracionRegla)
            .WithOne()
            .HasForeignKey<EnvioCobroExpediente>(x => x.AgendaGeneracionReglaId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
