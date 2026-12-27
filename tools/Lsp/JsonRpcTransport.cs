using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TypeScriptCS.Lsp;

internal sealed class JsonRpcTransport
{
    private const int ReadBufferSize = 8192;
    private const int MaxHeaderLineLength = 64 * 1024;
    private const int MaxContentLength = 128 * 1024 * 1024;
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly Stream _input;
    private readonly Stream _output;
    private readonly object _writeLock = new();
    private readonly byte[] _readBuffer = new byte[ReadBufferSize];
    private int _readOffset;
    private int _readCount;

    public JsonRpcTransport(Stream input, Stream output)
    {
        _input = input ?? throw new ArgumentNullException(nameof(input));
        _output = output ?? throw new ArgumentNullException(nameof(output));
    }

    public async Task<byte[]?> ReadPayloadAsync(CancellationToken cancellationToken)
    {
        int? contentLength = null;
        var sawHeader = false;

        while (true)
        {
            var line = await ReadHeaderLineAsync(cancellationToken).ConfigureAwait(false);
            if (line is null)
            {
                if (!sawHeader && contentLength is null)
                {
                    return null;
                }

                throw new EndOfStreamException("Unexpected end of input while reading JSON-RPC headers.");
            }

            if (line.Length == 0)
            {
                if (contentLength is not null)
                {
                    break;
                }

                continue;
            }

            sawHeader = true;
            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                throw new InvalidDataException($"Malformed JSON-RPC header '{line}'.");
            }

            var name = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (!name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedLength) ||
                parsedLength < 0 ||
                parsedLength > MaxContentLength)
            {
                throw new InvalidDataException($"Invalid Content-Length '{value}'.");
            }

            contentLength = parsedLength;
        }

        var length = contentLength.GetValueOrDefault();
        var payload = new byte[length];
        var offset = 0;
        while (offset < length)
        {
            var buffered = _readCount - _readOffset;
            if (buffered > 0)
            {
                var take = Math.Min(buffered, length - offset);
                Buffer.BlockCopy(_readBuffer, _readOffset, payload, offset, take);
                _readOffset += take;
                offset += take;
                if (_readOffset == _readCount)
                {
                    _readOffset = 0;
                    _readCount = 0;
                }

                continue;
            }

            var read = await _input.ReadAsync(payload.AsMemory(offset), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new EndOfStreamException("Unexpected end of input while reading a JSON-RPC payload.");
            }

            offset += read;
        }

        return payload;
    }

    public static JsonNode? ParsePayload(byte[] payload) => JsonNode.Parse(
        StrictUtf8.GetString(payload),
        nodeOptions: new JsonNodeOptions { PropertyNameCaseInsensitive = false },
        documentOptions: new JsonDocumentOptions { MaxDepth = 128 });

    public void Send(JsonNode message)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(message, SerializerOptions);
        var header = Encoding.ASCII.GetBytes($"Content-Length: {payload.Length}\r\n\r\n");
        lock (_writeLock)
        {
            _output.Write(header, 0, header.Length);
            _output.Write(payload, 0, payload.Length);
            _output.Flush();
        }
    }

    public void Flush()
    {
        lock (_writeLock)
        {
            _output.Flush();
        }
    }

    private async ValueTask<string?> ReadHeaderLineAsync(CancellationToken cancellationToken)
    {
        var bytes = new List<byte>(32);
        while (true)
        {
            var next = await ReadByteAsync(cancellationToken).ConfigureAwait(false);
            if (next < 0)
            {
                if (bytes.Count == 0)
                {
                    return null;
                }

                throw new EndOfStreamException("Unexpected end of input in a JSON-RPC header line.");
            }

            if (next == '\n')
            {
                break;
            }

            bytes.Add((byte)next);
            if (bytes.Count > MaxHeaderLineLength)
            {
                throw new InvalidDataException("JSON-RPC header line is too long.");
            }
        }

        if (bytes.Count > 0 && bytes[^1] == '\r')
        {
            bytes.RemoveAt(bytes.Count - 1);
        }

        return Encoding.ASCII.GetString(bytes.ToArray());
    }

    private async ValueTask<int> ReadByteAsync(CancellationToken cancellationToken)
    {
        if (_readOffset == _readCount)
        {
            _readCount = await _input.ReadAsync(_readBuffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            _readOffset = 0;
            if (_readCount == 0)
            {
                return -1;
            }
        }

        return _readBuffer[_readOffset++];
    }
}
