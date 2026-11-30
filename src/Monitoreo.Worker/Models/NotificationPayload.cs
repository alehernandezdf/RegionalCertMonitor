// BEGIN-FEAT::BE-665::2026-03-17::AHL::Records de payload y tipo de notificación
namespace Monitoreo.Worker.Models;

public record NotificationPayload(
    MonitoringResult Result,
    NotificationType Type,
    IReadOnlyList<string> Recipients,
    // FEAT::BE-672::2026-11-29::AHL::Si viene, es una alerta de LENTITUD (no de fallo): Result es la ultima muestra que completo el conteo
    SlowResponseAlert? SlowAlert = null);

public enum NotificationType
{
    Email,
    WhatsApp
}
// END-FEAT::BE-665::2026-03-17::AHL::Records de payload y tipo de notificación
