using Mantaras.Juridico.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Mantaras.Juridico.Infrastructure.Persistence.Configurations;

public sealed class SincronizacionCalendarioFeriadosConfiguration
    : IEntityTypeConfiguration<SincronizacionCalendarioFeriados>
{
    public void Configure(EntityTypeBuilder<SincronizacionCalendarioFeriados> builder)
    {
        builder.ToTable("SincronizacionesCalendarioFeriados");

        builder.HasKey(x => x.SincronizacionCalendarioFeriadosId);
        builder.Property(x => x.Fuente).HasMaxLength(100).IsRequired();
        builder.Property(x => x.UrlFuente).HasMaxLength(500).IsRequired();
        builder.Property(x => x.UsuarioSincronizacion).HasMaxLength(100);
        builder.Property(x => x.ClaveConfirmacion).HasMaxLength(64).IsRequired();
        builder.HasIndex(x => new { x.Anio, x.FechaSincronizacion });

        // Restrict: el historial no se borra con el calendario.
        builder
            .HasOne(x => x.Calendario)
            .WithMany(x => x.Sincronizaciones)
            .HasForeignKey(x => x.Anio)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
