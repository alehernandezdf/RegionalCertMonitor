// BEGIN-FEAT::BE-672::2026-11-29::AHL::Alerta de lentitud: N certificaciones exitosas por encima del umbral dentro de una ventana de tiempo
namespace Monitoreo.Worker.Models;

/// <summary>Una certificacion exitosa que supero el umbral de tiempo.</summary>
public record SlowResponseSample(DateTimeOffset At, long TransactionTimeMs);

/// <summary>
/// Resumen que dispara una alerta de LENTITUD (distinta a la de FALLO):
/// se juntaron <see cref="Count"/> certificaciones de mas de <see cref="ThresholdMs"/> ms
/// dentro de los ultimos <see cref="WindowMinutes"/> minutos para una misma sonda (pais + tipo).
/// </summary>
public record SlowResponseAlert(
    long ThresholdMs,
    int Count,
    int WindowMinutes,
    IReadOnlyList<SlowResponseSample> Samples)
{
    public long MaxMs => Samples.Count == 0 ? 0 : Samples.Max(s => s.TransactionTimeMs);
    public long MinMs => Samples.Count == 0 ? 0 : Samples.Min(s => s.TransactionTimeMs);
    public DateTimeOffset FirstAt => Samples.Count == 0 ? DateTimeOffset.MinValue : Samples.Min(s => s.At);
    public DateTimeOffset LastAt => Samples.Count == 0 ? DateTimeOffset.MinValue : Samples.Max(s => s.At);

    /// <summary>Tiempos en segundos, en orden cronologico, ej: "6.2s, 5.4s, 7.1s".</summary>
    public string TimesSummary() =>
        string.Join(", ", Samples.OrderBy(s => s.At).Select(s => $"{s.TransactionTimeMs / 1000.0:0.0}s"));
}
// END-FEAT::BE-672::2026-11-29::AHL::Alerta de lentitud
