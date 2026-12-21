using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using GraphQL;
using GraphQL.Execution;
using GraphQL.MicrosoftDI;
using GraphQL.Server.Transports.AspNetCore;
using GraphQL.Server.Transports.AspNetCore.WebSockets;
using GraphQL.Transport;
using GraphQL.Types;
using ExecutionContext = GraphQL.Execution.ExecutionContext;

namespace VantageApi;

internal sealed class LoadUpdateExecutionStrategy(IServiceScopeFactory scopeFactory) : ScopedSubscriptionExecutionStrategy(scopeFactory)
{
    // The transport queues messages immediately. Keep each load event in its operation's
    // delivery budget through GraphQL execution and until the socket actually sends it.
    private static readonly ConditionalWeakTable<ExecutionResult, Action> _acknowledgments = new();

    protected override async ValueTask<ExecutionResult> ProcessDataAsync(ExecutionContext context, ExecutionNode node, object? value)
    {
        var result = await base.ProcessDataAsync(context, node, value).ConfigureAwait(false);
        if (value is LoadUpdate { OnSent: { } onSent })
            _acknowledgments.Add(result, onSent);
        return result;
    }

    public static void Acknowledge(OperationMessage message)
    {
        if (message.Payload is ExecutionResult result && _acknowledgments.Remove(result, out var onSent))
            onSent();
    }
}

internal sealed class LoadUpdateHttpMiddleware : GraphQLHttpMiddleware<ISchema>
{
    private readonly IGraphQLTextSerializer _serializer;
    private readonly GraphQLWebSocketOptions _webSocketOptions;

    public LoadUpdateHttpMiddleware(RequestDelegate next, IGraphQLTextSerializer serializer, IDocumentExecuter<ISchema> executer,
        IServiceScopeFactory serviceScopeFactory, GraphQLHttpMiddlewareOptions options, IHostApplicationLifetime applicationLifetime)
        : base(next, serializer, executer, serviceScopeFactory, options, applicationLifetime)
    {
        _serializer = serializer;
        _webSocketOptions = options.WebSockets;
    }

    protected override IWebSocketConnection CreateWebSocketConnection(HttpContext context, WebSocket socket, CancellationToken cancellationToken)
        => new LoadUpdateSocket(context, socket, _serializer, _webSocketOptions, cancellationToken);

    private sealed class LoadUpdateSocket(HttpContext context, WebSocket socket, IGraphQLSerializer serializer,
        GraphQLWebSocketOptions options, CancellationToken cancellationToken)
        : WebSocketConnection(context, socket, serializer, options, cancellationToken)
    {
        protected override async Task OnSendMessageAsync(OperationMessage message)
        {
            await base.OnSendMessageAsync(message).ConfigureAwait(false);
            LoadUpdateExecutionStrategy.Acknowledge(message);
        }
    }
}
