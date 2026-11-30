using FieldEvents.Application.Events;
using FieldEvents.Application.Ingestion;
using FieldEvents.Application.Notifications;
using FieldEvents.Application.Technicians;
using Microsoft.Extensions.DependencyInjection;

namespace FieldEvents.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<NotificationService>();
        services.AddScoped<IngestEventHandler>();
        services.AddScoped<EventQueries>();
        services.AddScoped<EventCommands>();
        services.AddScoped<TechnicianQueries>();
        return services;
    }
}
