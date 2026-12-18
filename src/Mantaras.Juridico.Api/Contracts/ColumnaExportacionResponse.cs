namespace Mantaras.Juridico.Api.Contracts;

// Ítem de GET /api/{clientes|casos|expedientes}/exportar/columnas, en el orden del archivo.
// Predeterminada: la columna sale cuando la exportación se pide sin `columnas`.
public sealed record ColumnaExportacionResponse(string Clave, string Encabezado, bool Predeterminada);
