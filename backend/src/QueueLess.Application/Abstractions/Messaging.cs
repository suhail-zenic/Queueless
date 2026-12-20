using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;

namespace QueueLess.Application.Abstractions;

/// <summary>A command or query. Each use case is one request type with exactly one handler.</summary>
public interface IRequest<TResponse>;

public interface IRequestHandler<in TRequest, TResponse> where TRequest : IRequest<TResponse>
{
    Task<TResponse> Handle(TRequest request, CancellationToken cancellationToken);
}

public delegate Task<TResponse> RequestHandlerDelegate<TResponse>();

/// <summary>Cross-cutting logic (validation, logging…) wrapped around every handler.</summary>
public interface IPipelineBehavior<in TRequest, TResponse>
{
    Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken);
}

public interface ISender
{
    Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default);
}

/// <summary>
/// A small in-house mediator: finds the handler for a request and runs it inside the registered
/// pipeline behaviours. The generic wrapper for each request type is created by reflection once,
/// then cached.
/// </summary>
internal sealed class Sender(IServiceProvider services) : ISender
{
    private static readonly ConcurrentDictionary<Type, object> Wrappers = new();

    public Task<TResponse> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var wrapper = (HandlerWrapper<TResponse>)Wrappers.GetOrAdd(request.GetType(), static (type, responseType) =>
            Activator.CreateInstance(typeof(HandlerWrapper<,>).MakeGenericType(type, responseType))!, typeof(TResponse));
        return wrapper.Handle(request, services, cancellationToken);
    }

    private abstract class HandlerWrapper<TResponse>
    {
        public abstract Task<TResponse> Handle(object request, IServiceProvider services, CancellationToken cancellationToken);
    }

    private sealed class HandlerWrapper<TRequest, TResponse> : HandlerWrapper<TResponse> where TRequest : IRequest<TResponse>
    {
        public override Task<TResponse> Handle(object request, IServiceProvider services, CancellationToken cancellationToken)
        {
            var typed = (TRequest)request;
            var handler = services.GetRequiredService<IRequestHandler<TRequest, TResponse>>();

            RequestHandlerDelegate<TResponse> pipeline = () => handler.Handle(typed, cancellationToken);
            foreach (var behavior in services.GetServices<IPipelineBehavior<TRequest, TResponse>>().Reverse())
            {
                var next = pipeline;
                pipeline = () => behavior.Handle(typed, next, cancellationToken);
            }
            return pipeline();
        }
    }
}
