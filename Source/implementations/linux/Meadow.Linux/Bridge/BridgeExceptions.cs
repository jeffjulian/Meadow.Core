using System;

namespace Meadow.Bridge;

/// <summary>
/// Base exception type for Arduino Router / MCU Bridge failures.
/// </summary>
public class BridgeException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BridgeException"/> class with a message.
    /// </summary>
    /// <param name="message">The exception message.</param>
    public BridgeException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BridgeException"/> class with a message and inner exception.
    /// </summary>
    /// <param name="message">The exception message.</param>
    /// <param name="innerException">The inner exception.</param>
    public BridgeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Thrown when the Arduino Router socket is missing, unreachable, disconnected, or otherwise transport-failed.
/// This represents an infrastructure error, not an error returned by a registered RPC method.
/// </summary>
public class BridgeTransportException : BridgeException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BridgeTransportException"/> class with a message.
    /// </summary>
    /// <param name="message">The exception message.</param>
    public BridgeTransportException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BridgeTransportException"/> class with a message and inner exception.
    /// </summary>
    /// <param name="message">The exception message.</param>
    /// <param name="innerException">The inner exception.</param>
    public BridgeTransportException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Thrown when an Arduino Router RPC call does not complete within the configured timeout.
/// </summary>
public class BridgeTimeoutException : BridgeException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BridgeTimeoutException"/> class with a message.
    /// </summary>
    /// <param name="message">The exception message.</param>
    public BridgeTimeoutException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BridgeTimeoutException"/> class with a message and inner exception.
    /// </summary>
    /// <param name="message">The exception message.</param>
    /// <param name="innerException">The inner exception.</param>
    public BridgeTimeoutException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Thrown when a response from the Arduino Router cannot be parsed or does not match the MessagePack-RPC protocol.
/// </summary>
public class BridgeProtocolException : BridgeException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BridgeProtocolException"/> class with a message.
    /// </summary>
    /// <param name="message">The exception message.</param>
    public BridgeProtocolException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="BridgeProtocolException"/> class with a message and inner exception.
    /// </summary>
    /// <param name="message">The exception message.</param>
    /// <param name="innerException">The inner exception.</param>
    public BridgeProtocolException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// Thrown when the Arduino Router or the MCU sketch returns an application-level RPC error.
/// This is distinct from <see cref="BridgeTransportException"/>, which indicates the router or socket itself failed.
/// </summary>
public sealed class BridgeRpcException : BridgeException
{
    /// <summary>
    /// Router error code indicating that the requested method is not registered.
    /// For example, the companion MCU sketch is not running or does not expose the method.
    /// </summary>
    public const int MethodNotAvailableCode = 2;

    /// <summary>
    /// Gets the numeric error code returned in the RPC error payload.
    /// Codes 1-6 are Arduino Router codes; codes 0xFB-0xFF are sketch RPClite codes.
    /// </summary>
    public int Code { get; }

    /// <summary>
    /// Gets a value indicating whether the error indicates that the requested method is not available
    /// (for example, no companion sketch is running or the method was not registered with <c>Bridge.provide</c>).
    /// </summary>
    public bool IsMethodNotAvailable => Code == MethodNotAvailableCode;

    /// <summary>
    /// Gets the RPC method that produced this error, when known.
    /// </summary>
    public string? Method { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="BridgeRpcException"/> class.
    /// </summary>
    /// <param name="code">The RPC error code.</param>
    /// <param name="message">The RPC error message.</param>
    /// <param name="method">The RPC method name, when known.</param>
    public BridgeRpcException(int code, string message, string? method = null)
        : base(string.IsNullOrWhiteSpace(message)
            ? $"Arduino Router RPC call{(method == null ? string.Empty : $" '{method}'")} failed with code {code}."
            : $"Arduino Router RPC call{(method == null ? string.Empty : $" '{method}'")} failed with code {code}: {message}")
    {
        Code = code;
        Method = method;
    }
}
