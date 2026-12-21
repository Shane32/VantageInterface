using GraphQL;
using GraphQL.Server.Transports.AspNetCore.WebSockets.GraphQLWs;
using Microsoft.AspNetCore.Authentication.JwtBearer;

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
        builder.Services.AddGraphQL(graphQL => graphQL
            .AddAutoSchema<Query>()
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
