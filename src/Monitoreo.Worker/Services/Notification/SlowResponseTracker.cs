// BEGIN-FEAT::BE-672::2026-11-29::AHL::Contador de tiempos altos por sonda con ventana deslizante
using Monitoreo.Worker.Models;

namespace Monitoreo.Worker.Services.Notification;

/// <summary>
/// Lleva, por sonda (pais + tipo de certificacion), las certificaciones EXITOSAS que superaron el umbral de tiempo.
/// El PRIMER tiempo alto abre una ventana de <c>windowMinutes</c>. Si dentro de esa ventana se llega a <c>count</c>
/// muestras, devuelve la alerta y el contador de esa sonda vuelve a cero (la siguiente alerta necesita otras <c>count</c>).
/// Si la ventana se vence sin completar el conteo, se borra todo y el proximo tiempo alto abre una ventana nueva.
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

            // La ventana arranca con el primer tiempo alto. Si ya se vencio sin llegar al conteo, se reinicia desde cero.
            if (list.Count > 0 && at - list[0].At > window)
                list.Clear();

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
