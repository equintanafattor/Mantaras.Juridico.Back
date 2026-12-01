namespace Mantaras.Juridico.Application.Common.Interfaces;

// Sin ConfirmarAsync, se revierte al liberarla.
public interface ITransaccion : IAsyncDisposable
{
    Task ConfirmarAsync(CancellationToken cancellationToken = default);
}
