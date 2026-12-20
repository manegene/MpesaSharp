using System.Globalization;
using MpesaSharp;
using MpesaSharp.Auth;
using MpesaSharp.Callbacks;
using MpesaSharp.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Further set-up after <c>AddMpesa</c>.</summary>
public interface IMpesaBuilder
{
    /// <summary>The app's services.</summary>
    IServiceCollection Services { get; }
}

/// <summary>Adds M-Pesa to an app.</summary>
public static class MpesaServiceCollectionExtensions
{
    private sealed record Builder(IServiceCollection Services) : IMpesaBuilder;

    extension(IServiceCollection services)
    {
        /// <summary>
        /// Adds M-Pesa using a configuration section, normally <c>Configuration.GetSection("Mpesa")</c>.
        /// Callback settings are read from its <c>Callbacks</c> subsection.
        /// </summary>
        public IMpesaBuilder AddMpesa(IConfiguration section)
        {
            ArgumentNullException.ThrowIfNull(section);
            return services.AddMpesa(o => Bind(section, o), c => Bind(section.GetSection("Callbacks"), c));
        }

        /// <summary>Adds M-Pesa using code.</summary>
        /// <param name="client">Fills in the main client. Leave it out if you only use <see cref="IMpesaClientFactory.Create"/>.</param>
        /// <param name="callbacks">Fills in the callback settings.</param>
        public IMpesaBuilder AddMpesa(Action<MpesaOptions>? client = null, Action<MpesaCallbackOptions>? callbacks = null)
        {
            ArgumentNullException.ThrowIfNull(services);
            services.AddOptions();
            services.AddLogging();
            services.AddHttpClient(Transport.HttpClientName, http => http.Timeout = Timeout.InfiniteTimeSpan);
            services.TryAddSingleton(TimeProvider.System);
            services.TryAddSingleton<IMpesaTokenStore, MemoryTokenStore>();
            services.TryAddSingleton<TokenProvider>();
            services.TryAddSingleton<Transport>();
            services.TryAddSingleton(sp => new MpesaCallbackUrls(sp.GetRequiredService<IOptions<MpesaCallbackOptions>>().Value));
            services.TryAddSingleton<IMpesaClientFactory, MpesaClientFactory>();
            services.TryAddTransient(sp => sp.GetRequiredService<IMpesaClientFactory>().Get());

            if (client is not null)
                services.Configure(IMpesaClientFactory.DefaultName, client);
            if (callbacks is not null)
                services.Configure(callbacks);
            return new Builder(services);
        }
    }

    extension(IMpesaBuilder builder)
    {
        /// <summary>Adds another client from configuration. Get it with <see cref="IMpesaClientFactory.Get"/>.</summary>
        public IMpesaBuilder AddClient(string name, IConfiguration section) => builder.AddClient(name, o => Bind(section, o));

        /// <summary>Adds another client from code. Get it with <see cref="IMpesaClientFactory.Get"/>.</summary>
        public IMpesaBuilder AddClient(string name, Action<MpesaOptions> configure)
        {
            builder.Services.Configure(name, configure);
            return builder;
        }

        /// <summary>
        /// Shares access tokens through the app's distributed cache. Use this as soon as more than one instance of your app runs,
        /// because each new token cancels the one before it. Register a cache as well, for example with <c>AddStackExchangeRedisCache</c>.
        /// </summary>
        public IMpesaBuilder UseDistributedTokenStore()
        {
            builder.Services.Replace(ServiceDescriptor.Singleton<IMpesaTokenStore, DistributedTokenStore>());
            return builder;
        }

        /// <summary>
        /// Changes the HTTP client, for example to add a proxy. Do not add automatic retries here: they would repeat payments.
        /// The library already retries the calls for which that is safe.
        /// </summary>
        public IMpesaBuilder ConfigureHttpClient(Action<IHttpClientBuilder> configure)
        {
            configure(builder.Services.AddHttpClient(Transport.HttpClientName));
            return builder;
        }
    }

    // Written out by hand so that the library works with trimming and native AOT without any source generator.
    private static void Bind(IConfiguration section, MpesaOptions o)
    {
        if (section["Environment"] is { Length: > 0 } environment)
        {
            o.Environment = Enum.TryParse<MpesaEnvironment>(environment, ignoreCase: true, out var parsed) && Enum.IsDefined(parsed)
                ? parsed
                : throw new MpesaConfigurationException($"Mpesa:Environment is '{environment}'. Use Sandbox or Production.");
        }

        o.ConsumerKey = section[nameof(o.ConsumerKey)] ?? o.ConsumerKey;
        o.ConsumerSecret = section[nameof(o.ConsumerSecret)] ?? o.ConsumerSecret;
        o.ShortCode = section[nameof(o.ShortCode)] ?? o.ShortCode;
        o.TillNumber = section[nameof(o.TillNumber)] ?? o.TillNumber;
        o.Passkey = section[nameof(o.Passkey)] ?? o.Passkey;
        o.PayoutShortCode = section[nameof(o.PayoutShortCode)] ?? o.PayoutShortCode;
        o.InitiatorName = section[nameof(o.InitiatorName)] ?? o.InitiatorName;
        o.InitiatorPassword = section[nameof(o.InitiatorPassword)] ?? o.InitiatorPassword;
        o.SecurityCredential = section[nameof(o.SecurityCredential)] ?? o.SecurityCredential;
        o.CertificatePath = section[nameof(o.CertificatePath)] ?? o.CertificatePath;
        o.PartnerName = section[nameof(o.PartnerName)] ?? o.PartnerName;
        o.BillManagerAppKey = section[nameof(o.BillManagerAppKey)] ?? o.BillManagerAppKey;
        if (section[nameof(o.Timeout)] is { Length: > 0 } timeout)
        {
            o.Timeout = TimeSpan.TryParse(timeout, CultureInfo.InvariantCulture, out var parsed) && parsed > TimeSpan.Zero
                ? parsed
                : throw new MpesaConfigurationException($"Mpesa:Timeout is '{timeout}'. Use a form such as 00:01:00.");
        }

        if (section[nameof(o.BaseAddress)] is { Length: > 0 } address)
            o.BaseAddress = new Uri(address.TrimEnd('/') + "/");
    }

    private static void Bind(IConfiguration section, MpesaCallbackOptions o)
    {
        o.BaseUrl = section[nameof(o.BaseUrl)] ?? o.BaseUrl;
        o.Secret = section[nameof(o.Secret)] ?? o.Secret;
        o.PathPrefix = section[nameof(o.PathPrefix)] ?? o.PathPrefix;
        foreach (var network in section.GetSection(nameof(o.AllowedNetworks)).GetChildren())
        {
            if (network.Value is { Length: > 0 } value)
                o.AllowedNetworks.Add(value);
        }
    }
}
