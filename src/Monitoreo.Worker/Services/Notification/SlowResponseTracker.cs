// BEGIN-FEAT::BE-672::2026-11-29::AHL::Contador de tiempos altos por sonda con ventana deslizante
using Monitoreo.Worker.Models;

namespace Monitoreo.Worker.Services.Notification;

/// <summary>
/// Lleva, por sonda (pais + tipo de certificacion), las certificaciones EXITOSAS que superaron el umbral de tiempo.
/// Cuando dentro de la ventana se acumulan <c>count</c> muestras, devuelve la alerta y reinicia el contador de esa sonda,
/// asi que la siguiente alerta necesita otras <c>count</c> muestras nuevas. Las muestras mas viejas que la ventana
/// se descartan solas: si pasan los minutos sin completar el conteo, el contador vuelve a empezar.
/// Los fallos (ResultStatus=false, incluidos los ceros por timeout) NO cuentan aqui: ya tienen su alerta propia.
/// </summary>
public class SlowResponseTracker
{
    private readonly Dictionary<string, List<SlowResponseSample>> _samples = new();
    private readonly object _lock = new();

    /// <summary>
    /// Registra una certificacion. Devuelve la alerta si con esta muestra se completo el conteo; si no, null.
    /// </summary>
    public SlowResponseAlert? Register(
        string country, CertificationType type, long transactionTimeMs, DateTimeOffset at,
        long thresholdMs, int count, int windowMinutes)
    {
        if (count <= 0 || windowMinutes <= 0 || thresholdMs <= 0)
            return null;

        var key = $"{country}_{type}";
        var window = TimeSpan.FromMinutes(windowMinutes);

        lock (_lock)
        {
            if (!_samples.TryGetValue(key, out var list))
            {
                list = new List<SlowResponseSample>();
                _samples[key] = list;
            }

            // Descartar lo que quedo fuera de la ventana (reinicio natural del contador)
            list.RemoveAll(s => at - s.At > window);

            if (transactionTimeMs <= thresholdMs)
                return null;

            list.Add(new SlowResponseSample(at, transactionTimeMs));

            if (list.Count < count)
                return null;

            var alert = new SlowResponseAlert(thresholdMs, count, windowMinutes, list.OrderBy(s => s.At).ToList());
            list.Clear(); // reinicio: la proxima alerta necesita 'count' muestras nuevas
            return alert;
        }
    }

    /// <summary>Muestras vigentes de una sonda (para diagnostico/tests).</summary>
    public int PendingCount(string country, CertificationType type)
    {
        lock (_lock)
        {
            return _samples.TryGetValue($"{country}_{type}", out var list) ? list.Count : 0;
        }
    }
}
// END-FEAT::BE-672::2026-11-29::AHL::Contador de tiempos altos por sonda con ventana deslizante
