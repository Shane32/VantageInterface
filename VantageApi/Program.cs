using GraphQL;
using GraphQL.Server.Transports.AspNetCore.WebSockets.GraphQLWs;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using VantageInterface;

namespace VantageApi;

public sealed class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        var authentication = builder.Configuration.GetSection("Authentication");

        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(ConfigureBearer)
            .AddJwtBearer(WebSocketAuthentication.BearerScheme, options => {
                ConfigureBearer(options);
                options.Events.OnMessageReceived = WebSocketAuthentication.ReceiveTokenAsync;
            });
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<VConnectionManager>();
        builder.Services.AddSingleton<ControllerSessions>();
        builder.Services.AddOptions<HomeRegistryOptions>()
            .BindConfiguration("Homes")
            .Validate(options => !string.IsNullOrWhiteSpace(options.FilePath), "A home registry file path is required.")
            .Validate(options => options.ControllerNetworks.All(ControllerEndpointPolicy.IsValidRule),
                "Each controller network requires a subject and a private network CIDR.")
            .ValidateOnStart();
        builder.Services.AddSingleton<HomeRegistry>();
        builder.Services.AddSingleton<ControllerEndpointPolicy>();
        builder.Services.AddGraphQL(graphQL => graphQL
            .AddAutoSchema<Query>(schema => schema.WithMutation<Mutation>())
            .AddSystemTextJson()
            .AddScopedSubscriptionExecutionStrategy()
            .AddWebSocketAuthentication<WebSocketAuthentication>());

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseWebSockets();
        app.UseGraphQL("/graphql", options => {
            options.AuthorizationRequired = true;
            options.WebSockets.SupportedWebSocketSubProtocols = [SubscriptionServer.SubProtocol];
            options.WebSockets.DisconnectAfterErrorEvent = true;
        });

        await app.RunAsync();

        void ConfigureBearer(JwtBearerOptions options)
        {
            options.Authority = authentication["Authority"];
            options.Audience = authentication["Audience"];
            options.MapInboundClaims = false;
        }
    }
}
