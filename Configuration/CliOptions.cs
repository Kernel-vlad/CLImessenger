using System.Net;
using CliMessenger.Protocol;

namespace CliMessenger.Configuration;

public sealed record CliOptions(bool IsHost, string Nick, int Port, IPAddress Address, string? DataDirectory)
{
    public const string UsageText = """
        Usage:
          CliMessenger --host    --nick <name> [--port <port>] [--address <ip>] [--data-dir <path>]
          CliMessenger --connect --nick <name> [--port <port>] [--address <ip>] [--data-dir <path>]

        Options:
          --host             Listen for a single peer (127.0.0.1 by default).
          --connect          Connect to a host.
          --nick <name>      Local nickname (1-32 characters, required).
          --port <port>      TCP port, 1-65535 (default: 5050).
          --address <ip>     IP address to bind/connect to (default: 127.0.0.1).
          --data-dir <path>  Directory for local JSONL chat history.
          -h, --help         Show this help.
        """;

    public static CliOptions Parse(string[] args)
    {
        if (args.Length == 0)
        {
            throw new CliArgumentException("No arguments were provided.");
        }

        bool? isHost = null;
        string? nick = null;
        int? port = null;
        string? address = null;
        string? dataDirectory = null;

        for (int i = 0; i < args.Length; i++)
        {
            string argument = args[i];
            string name = argument;
            string? inlineValue = null;

            int equalsIndex = argument.IndexOf('=');
            if (equalsIndex > 0)
            {
                name = argument[..equalsIndex];
                inlineValue = argument[(equalsIndex + 1)..];
            }

            string TakeValue()
            {
                if (inlineValue is not null)
                {
                    if (inlineValue.Length == 0)
                    {
                        throw new CliArgumentException($"Option '{name}' requires a value.");
                    }

                    return inlineValue;
                }

                if (i + 1 >= args.Length)
                {
                    throw new CliArgumentException($"Option '{name}' requires a value.");
                }

                return args[++i];
            }

            void EnsureNoInlineValue()
            {
                if (inlineValue is not null)
                {
                    throw new CliArgumentException($"Option '{name}' does not take a value.");
                }
            }

            switch (name)
            {
                case "--host":
                    EnsureNoInlineValue();
                    if (isHost == true)
                    {
                        throw new CliArgumentException("Option '--host' was specified more than once.");
                    }

                    if (isHost == false)
                    {
                        throw new CliArgumentException("Options '--host' and '--connect' cannot be used together.");
                    }

                    isHost = true;
                    break;

                case "--connect":
                    EnsureNoInlineValue();
                    if (isHost == false)
                    {
                        throw new CliArgumentException("Option '--connect' was specified more than once.");
                    }

                    if (isHost == true)
                    {
                        throw new CliArgumentException("Options '--host' and '--connect' cannot be used together.");
                    }

                    isHost = false;
                    break;

                case "--nick":
                    if (nick is not null)
                    {
                        throw new CliArgumentException("Option '--nick' was specified more than once.");
                    }

                    string nickValue = TakeValue().Trim();
                    if (!NickValidator.IsValid(nickValue, out string nickError))
                    {
                        throw new CliArgumentException(nickError);
                    }

                    nick = nickValue;
                    break;

                case "--port":
                    if (port is not null)
                    {
                        throw new CliArgumentException("Option '--port' was specified more than once.");
                    }

                    if (!int.TryParse(TakeValue(), out int parsedPort) || parsedPort < 1 || parsedPort > 65535)
                    {
                        throw new CliArgumentException("Port must be an integer between 1 and 65535.");
                    }

                    port = parsedPort;
                    break;

                case "--address":
                    if (address is not null)
                    {
                        throw new CliArgumentException("Option '--address' was specified more than once.");
                    }

                    string addressValue = TakeValue();
                    if (!IPAddress.TryParse(addressValue, out IPAddress? parsedAddress))
                    {
                        throw new CliArgumentException($"Invalid IP address: '{addressValue}'.");
                    }

                    address = parsedAddress.ToString();
                    break;

                case "--data-dir":
                    if (dataDirectory is not null)
                    {
                        throw new CliArgumentException("Option '--data-dir' was specified more than once.");
                    }

                    string dataValue = TakeValue();
                    if (string.IsNullOrWhiteSpace(dataValue))
                    {
                        throw new CliArgumentException("Option '--data-dir' requires a non-empty path.");
                    }

                    dataDirectory = dataValue;
                    break;

                default:
                    throw new CliArgumentException($"Unknown argument: '{argument}'.");
            }
        }

        if (isHost is null)
        {
            throw new CliArgumentException("Specify either '--host' or '--connect'.");
        }

        if (nick is null)
        {
            throw new CliArgumentException("Option '--nick' is required.");
        }

        IPAddress finalAddress = address is null ? IPAddress.Loopback : IPAddress.Parse(address);
        return new CliOptions(isHost.Value, nick, port ?? ProtocolConstants.DefaultPort, finalAddress, dataDirectory);
    }
}

public sealed class CliArgumentException : Exception
{
    public CliArgumentException(string message) : base(message)
    {
    }
}
