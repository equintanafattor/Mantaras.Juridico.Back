using Mantaras.Juridico.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Mantaras.Juridico.Infrastructure.Persistence;

internal sealed class TransaccionConBloqueo : ITransaccion
{
    private readonly IDbContextTransaction _transaccion;

    private TransaccionConBloqueo(IDbContextTransaction transaccion)
    {
        _transaccion = transaccion;
    }

    // Abre una transacción y ejecuta las sentencias de bloqueo en el orden recibido.
    // Los datos se tienen que leer después: así incluyen lo confirmado durante la espera.
    public static async Task<ITransaccion> IniciarAsync(
        DbContext dbContext,
        CancellationToken cancellationToken,
        params FormattableString[] bloqueos
    )
    {
        var transaccion = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        try
        {
            foreach (var bloqueo in bloqueos)
            {
                await dbContext.Database.ExecuteSqlInterpolatedAsync(bloqueo, cancellationToken);
            }
        }
        catch
        {
            await transaccion.DisposeAsync();
            throw;
        }

        return new TransaccionConBloqueo(transaccion);
    }

    public Task ConfirmarAsync(CancellationToken cancellationToken = default) =>
        _transaccion.CommitAsync(cancellationToken);

    public ValueTask DisposeAsync() => _transaccion.DisposeAsync();
}
