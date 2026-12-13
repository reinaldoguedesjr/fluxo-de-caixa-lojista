using CashFlow.Management.Application.Calendar;
using CashFlow.Management.Application.Entries.GetEntryById;
using CashFlow.Management.Application.Entries.RecordEntry;
using CashFlow.Management.Application.Entries.SearchEntries;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace CashFlow.Management.Application.DependencyInjection;

/// <summary>
/// A aplicação registra os próprios casos de uso e validadores; o host só fornece configuração e implementações das
/// portas. <see cref="BusinessCalendarOptions"/> é configurado pelo host via <c>services.Configure</c>.
/// </summary>
public static class ManagementApplicationServiceCollectionExtensions
{
    public static IServiceCollection AddManagementApplication(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<BusinessCalendarOptions>();
        services.TryAddSingleton<IBusinessCalendar>(provider => new BusinessCalendar(
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<IOptions<BusinessCalendarOptions>>().Value));

        services.AddValidatorsFromAssembly(typeof(AssemblyMarker).Assembly, ServiceLifetime.Singleton);

        services.AddScoped<RecordEntryHandler>();
        services.AddScoped<GetEntryByIdHandler>();
        services.AddScoped<SearchEntriesHandler>();

        return services;
    }
}
