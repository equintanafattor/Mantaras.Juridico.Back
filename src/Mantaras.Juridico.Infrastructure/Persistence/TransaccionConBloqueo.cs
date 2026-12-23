using Mantaras.Juridico.Application.Common.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Mantaras.Juridico.Infrastructure.Persistence;

internal sealed class TransaccionConBloqueo : ITransaccion
{
    private const string PuntoDeGuardado = "transaccion_con_bloqueo";

    private readonly IDbContextTransaction _transaccion;
    private readonly bool _anidada;
    private bool _confirmada;

    private TransaccionConBloqueo(IDbContextTransaction transaccion, bool anidada)
    {
        _transaccion = transaccion;
        _anidada = anidada;
    }

    // Abre una transacción y ejecuta las sentencias de bloqueo en el orden recibido.
    // Los datos se tienen que leer después: así incluyen lo confirmado durante la espera.
    public static async Task<ITransaccion> IniciarAsync(
        DbContext dbContext,
        CancellationToken cancellationToken,
        params FormattableString[] bloqueos
    )
    {
        // Si quien llama ya abrió una transacción, la operación se suma a ella con un punto de
        // guardado: confirmarla lo libera y descartarla vuelve a él, sin tocar lo anterior.
        var actual = dbContext.Database.CurrentTransaction;
        var transaccion = new TransaccionConBloqueo(
            actual ?? await dbContext.Database.BeginTransactionAsync(cancellationToken),
            anidada: actual is not null
        );

        try
        {
            if (transaccion._anidada)
            {
                await transaccion._transaccion.CreateSavepointAsync(PuntoDeGuardado, cancellationToken);
            }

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

        return transaccion;
    }

    public async Task ConfirmarAsync(CancellationToken cancellationToken = default)
    {
        if (_anidada)
        {
            await _transaccion.ReleaseSavepointAsync(PuntoDeGuardado, cancellationToken);
        }
        else
        {
            await _transaccion.CommitAsync(cancellationToken);
        }

        _confirmada = true;
    }

    public async ValueTask DisposeAsync()
    {
        if (!_anidada)
        {
            await _transaccion.DisposeAsync();
        }
        else if (!_confirmada)
        {
            await _transaccion.RollbackToSavepointAsync(PuntoDeGuardado);
        }
    }
}
