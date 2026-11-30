// BEGIN-FEAT::BE-661::2026-03-17::AHL::Orquestador de ciclo de monitoreo: certificación, persistencia, gate y notificaciones
using Monitoreo.Worker.Models;
using Monitoreo.Worker.Services.Certification;
using Monitoreo.Worker.Services.Notification;
using Monitoreo.Worker.Services.Persistence;
using Monitoreo.Worker.Services.Observability;

namespace Monitoreo.Worker.Services.Orchestration;

public class MonitoringOrchestrator : IMonitoringOrchestrator
{
    private readonly IEnumerable<ICertificationService> _certServices;
    private readonly IMonitoringRepository _repository;
    private readonly IEnumerable<INotificationService> _notifiers;
    private readonly INotificationGateService _notificationGate;
    private readonly IMetricsPublisher _metricsPublisher;
    private readonly INotificationRecipientsService _recipientsService;
    private readonly ILogger<MonitoringOrchestrator> _logger;
    // FEAT::BE-672::2026-11-29::AHL::Contador de tiempos altos por sonda (el orquestador es singleton, vive todo el proceso)
    private readonly SlowResponseTracker _slowTracker = new();

    public MonitoringOrchestrator(
        IEnumerable<ICertificationService> certServices,
        IMonitoringRepository repository,
        IEnumerable<INotificationService> notifiers,
        INotificationGateService notificationGate,
        IMetricsPublisher metricsPublisher,
        INotificationRecipientsService recipientsService,
        ILogger<MonitoringOrchestrator> logger)
    {
        _certServices = certServices;
        _repository = repository;
        _notifiers = notifiers;
        _notificationGate = notificationGate;
        _metricsPublisher = metricsPublisher;
        _recipientsService = recipientsService;
        _logger = logger;
    }

    public async Task ExecuteCycleAsync(CountryConfig config, CancellationToken ct)
    {
        using var _ = _logger.BeginScope(new Dictionary<string, object>
        {
            ["Country"] = config.CountryCode,
            ["CorrelationId"] = Guid.NewGuid().ToString("N")[..8]
        });

        _logger.LogInformation("Iniciando ciclo de monitoreo para {Country}", config.CountryCode);

        // 1. Ejecutar certificaciones habilitadas para este pais EN PARALELO
        // FEAT::BE-661::2026-03-31::AHL::Certificaciones en paralelo dentro de cada país
        var certTasks = new List<Task<MonitoringResult?>>();
        foreach (var certService in _certServices)
        {
            if (certService.Type == CertificationType.API && !config.ApiEnabled)
                continue;
            if (certService.Type == CertificationType.NUC && string.IsNullOrEmpty(config.NucCertEndpoint))
                continue;
            if (certService.Type == CertificationType.ASMX && string.IsNullOrEmpty(config.AsmxEndpoint))
                continue;

            var svc = certService;
            certTasks.Add(Task.Run(async () =>
            {
                try
                {
                    using var scope = _logger.BeginScope(new Dictionary<string, object>
                    {
                        ["CertificationType"] = svc.Type.ToString()
                    });
                    return (MonitoringResult?)await svc.CertifyAsync(config, ct);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error en certificacion {CertType} para {Country}",
                        svc.Type, config.CountryCode);
                    return null;
                }
            }, ct));
        }

        await Task.WhenAll(certTasks);
        var results = certTasks
            .Where(t => t.Result != null)
            .Select(t => t.Result!)
            .ToList();

        // 2. Persistir resultados (SIEMPRE, independiente de flags de notificación)
        foreach (var result in results)
        {
            try
            {
                await _repository.WriteResultAsync(result, ct);
                // FEAT::BE-670::2026-03-17::AHL::Publicar métricas CloudWatch después de persistir
                await _metricsPublisher.PublishCertificationMetricAsync(result, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error persistiendo resultado {Country}/{CertType}",
                    result.Country, result.CertificationType);
            }
        }

        // 3. Evaluar notificaciones para CUALQUIER fallo (ResultStatus = false):
        //    - Ceros: transaccion sin respuesta (timeout >60s o fallo de conexion)
        //    - Errores de negocio / rechazos: respondio pero con code != 1
        //    NO se notifica por lentitud sola (si respondio OK aunque tarde).
        // FIX::BE-672::2026-06-01::AHL::Notificar todo fallo (ceros + rechazos), pero NO lentitud
        var alertResults = results.Where(r => !r.ResultStatus).ToList();

        foreach (var result in alertResults)
        {
            await TryNotifyAsync(config, result, NotificationChannel.Email, ct);
            await TryNotifyAsync(config, result, NotificationChannel.WhatsApp, ct);
        }

        // BEGIN-FEAT::BE-672::2026-11-29::AHL::Alerta de LENTITUD (separada de la de fallo).
        //    Solo certificaciones EXITOSAS que superaron AlertThresholdMs. Cuando una sonda junta
        //    SlowAlertCount de esas dentro de SlowAlertWindowMinutes, se avisa UNA vez y el contador se reinicia.
        var slowAlerts = 0;
        if (config.SlowAlertEnabled)
        {
            foreach (var result in results.Where(r => r.ResultStatus))
            {
                var slow = _slowTracker.Register(
                    config.CountryCode, result.CertificationType, result.TransactionTimeMs, result.CreatedAt,
                    config.AlertThresholdMs, config.SlowAlertCount, config.SlowAlertWindowMinutes);

                if (slow is null)
                {
                    if (result.TransactionTimeMs > config.AlertThresholdMs)
                        _logger.LogWarning("Tiempo alto {Ms} ms (> {Threshold} ms) en {Country}/{CertType}: {Pending}/{Count} en ventana de {Window} min",
                            result.TransactionTimeMs, config.AlertThresholdMs, config.CountryCode, result.CertificationType,
                            _slowTracker.PendingCount(config.CountryCode, result.CertificationType), config.SlowAlertCount, config.SlowAlertWindowMinutes);
                    continue;
                }

                slowAlerts++;
                _logger.LogWarning("ALERTA DE LENTITUD {Country}/{CertType}: {Count} certificaciones > {Threshold} ms en {Window} min (max {Max} ms)",
                    config.CountryCode, result.CertificationType, slow.Count, slow.ThresholdMs, slow.WindowMinutes, slow.MaxMs);

                await TryNotifyAsync(config, result, NotificationChannel.Email, ct, slow);
                await TryNotifyAsync(config, result, NotificationChannel.WhatsApp, ct, slow);
            }
        }
        // END-FEAT::BE-672::2026-11-29::AHL::Alerta de LENTITUD

        _logger.LogInformation(
            "Ciclo completado para {Country}: {Total} certificaciones, {Alerts} alertas de fallo, {SlowAlerts} alertas de lentitud",
            config.CountryCode, results.Count, alertResults.Count, slowAlerts);
    }

    private async Task TryNotifyAsync(
        CountryConfig config, MonitoringResult result, NotificationChannel channel, CancellationToken ct,
        SlowResponseAlert? slowAlert = null)
    {
        // La alerta de lentitud usa su propia clave en el gate (cooldown independiente de la de fallo)
        var gateType = slowAlert is null ? result.CertificationType.ToString() : $"{result.CertificationType}_LENTO";
        var gate = await _notificationGate.EvaluateAsync(config.CountryCode, gateType, channel, ct);

        if (!gate.IsAllowed)
        {
            _logger.LogDebug("Notificación {Channel} suprimida para {Country}/{CertType}: {Reason}",
                channel, config.CountryCode, result.CertificationType, gate.SuppressedReason);
            return;
        }

        // BEGIN-FEAT::BE-672::2026-07-20::AHL::Destinatarios desde BD (notification_recipients); appsettings queda como fallback si la tabla esta vacia o falla
        var notificationType = channel == NotificationChannel.Email ? NotificationType.Email : NotificationType.WhatsApp;

        var recipients = await _recipientsService.GetRecipientsAsync(config.CountryCode, channel, ct);
        if (recipients.Count == 0)
        {
            recipients = channel == NotificationChannel.Email ? config.EmailRecipients : config.WhatsAppNumbers;
            _logger.LogDebug("Destinatarios {Channel} desde appsettings (fallback): {Count}", channel, recipients.Count);
        }
        // END-FEAT::BE-672::2026-07-20::AHL::Destinatarios desde BD

        var payload = new NotificationPayload(result, notificationType, recipients, slowAlert);

        foreach (var notifier in _notifiers)
        {
            try
            {
                await notifier.NotifyAsync(payload, ct);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error enviando notificación {Channel} para {Country}/{CertType}",
                    channel, config.CountryCode, result.CertificationType);
            }
        }
    }
}
// END-FEAT::BE-661::2026-03-17::AHL::Orquestador de ciclo de monitoreo: certificación, persistencia, gate y notificaciones
