using System.Net.Http.Headers;
using System.Security.Claims;
using GraphQL;
using GraphQL.Server.Transports.AspNetCore.WebSockets;
using GraphQL.Transport;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace VantageApi;

internal sealed class WebSocketAuthentication(IGraphQLSerializer serializer) : IWebSocketAuthenticationService
{
    public const string BearerScheme = "WebSocketBearer";
    private static readonly object _tokenKey = new();

    public async Task AuthenticateAsync(IWebSocketConnection connection, string subProtocol, OperationMessage operationMessage)
    {
        var payload = serializer.ReadNode<Inputs>(operationMessage.Payload);
        if (payload == null || !payload.TryGetValue("Authorization", out var authorization))
            return;

        var context = connection.HttpContext;
        context.User = new ClaimsPrincipal(new ClaimsIdentity());
        if (authorization is not string headerValue ||
            !AuthenticationHeaderValue.TryParse(headerValue, out var header) ||
            !string.Equals(header.Scheme, JwtBearerDefaults.AuthenticationScheme, StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(header.Parameter))
            return;

        // The HTTP authentication handler may have run before the init message arrived.
        context.Items[_tokenKey] = header.Parameter;
        try {
            var result = await context.AuthenticateAsync(BearerScheme);
            if (result.Succeeded && result.Principal != null)
                context.User = result.Principal;
        } finally {
            context.Items.Remove(_tokenKey);
        }
    }

    internal static Task ReceiveTokenAsync(MessageReceivedContext context)
    {
        if (context.HttpContext.Items.TryGetValue(_tokenKey, out var token) && token is string tokenValue)
            context.Token = tokenValue;
        else
            context.NoResult();

        return Task.CompletedTask;
    }
}
