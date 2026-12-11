using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace PsvPrint.Protocol;

/// <summary>
/// Streams XPS job data in authenticated chunks. The destination should be a temporary file
/// until decryption completes successfully, because later chunks or the final signature may fail.
/// </summary>
public static class JobCrypto
{
    private static readonly byte[] Magic = "PSVJOB1\n"u8.ToArray();
    private const int SaltSize = 16;
    private const int NoncePrefixSize = 4;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int Sha256Size = 32;
    private const int MaxPublicKeyBytes = 1024;
    private const int MaxSignatureBytes = 256;

    public static async Task EncryptAsync(
        Stream plaintext,
        Stream destination,
        Guid jobId,
        string clientId,
        string hostId,
        PrintSettings? settings,
        byte[] hostAgreementPublicKey,
        ECDsa clientSigningKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(hostAgreementPublicKey);
        ArgumentNullException.ThrowIfNull(clientSigningKey);
        ValidateContext(plaintext, destination, jobId, clientId, hostId, settings);

        using var ephemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        using var hostPublic = ECDiffieHellman.Create();
        hostPublic.ImportSubjectPublicKeyInfo(hostAgreementPublicKey, out var bytesRead);
        if (bytesRead != hostAgreementPublicKey.Length)
        {
            throw new InvalidDataException("Host agreement key has trailing data.");
        }

        var ephemeralPublicKey = ephemeral.ExportSubjectPublicKeyInfo();
        if (ephemeralPublicKey.Length > MaxPublicKeyBytes)
        {
            throw new InvalidDataException("Ephemeral agreement key is too large.");
        }

        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var noncePrefix = RandomNumberGenerator.GetBytes(NoncePrefixSize);
        var context = BuildContext(jobId, clientId, hostId, settings);
        var key = ephemeral.DeriveKeyFromHash(hostPublic.PublicKey, HashAlgorithmName.SHA256, salt, context);

        try
        {
            await destination.WriteAsync(Magic, cancellationToken);
            var keyLength = new byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(keyLength, checked((ushort)ephemeralPublicKey.Length));
            await destination.WriteAsync(keyLength, cancellationToken);
            await destination.WriteAsync(ephemeralPublicKey, cancellationToken);
            await destination.WriteAsync(salt, cancellationToken);
            await destination.WriteAsync(noncePrefix, cancellationToken);

            using var aes = new AesGcm(key, TagSize);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var inputBuffer = new byte[ProtocolConstants.EncryptionChunkBytes];
            var outputBuffer = new byte[inputBuffer.Length];
            var tag = new byte[TagSize];
            long totalBytes = 0;
            ulong sequence = 0;

            while (true)
            {
                var count = await ReadChunkAsync(plaintext, inputBuffer, cancellationToken);
                if (count == 0)
                {
                    break;
                }

                totalBytes += count;
                if (totalBytes > ProtocolConstants.MaxPrintJobBytes)
                {
                    throw new InvalidDataException("Print job exceeds the 100 MiB limit.");
                }

                hash.AppendData(inputBuffer, 0, count);
                var nonce = BuildNonce(noncePrefix, sequence);
                var aad = BuildChunkAad(context, sequence, count);
                aes.Encrypt(nonce, inputBuffer.AsSpan(0, count), outputBuffer.AsSpan(0, count), tag, aad);

                var length = new byte[4];
                BinaryPrimitives.WriteInt32BigEndian(length, count);
                await destination.WriteAsync(length, cancellationToken);
                await destination.WriteAsync(outputBuffer.AsMemory(0, count), cancellationToken);
                await destination.WriteAsync(tag, cancellationToken);
                sequence++;
            }

            var plainHash = hash.GetHashAndReset();
            var signatureInput = BuildSignatureInput(context, totalBytes, plainHash);
            var signature = clientSigningKey.SignData(signatureInput, HashAlgorithmName.SHA256);
            if (signature.Length > MaxSignatureBytes)
            {
                throw new InvalidDataException("Client signature is too large.");
            }

            await destination.WriteAsync(new byte[4], cancellationToken);
            var footer = new byte[8];
            BinaryPrimitives.WriteInt64BigEndian(footer, totalBytes);
            await destination.WriteAsync(footer, cancellationToken);
            await destination.WriteAsync(plainHash, cancellationToken);
            var signatureLength = new byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(signatureLength, checked((ushort)signature.Length));
            await destination.WriteAsync(signatureLength, cancellationToken);
            await destination.WriteAsync(signature, cancellationToken);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    public static async Task DecryptAsync(
        Stream encrypted,
        Stream destination,
        Guid jobId,
        string clientId,
        string hostId,
        PrintSettings? settings,
        byte[] hostAgreementPrivateKey,
        byte[] clientSigningPublicKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(encrypted);
        ArgumentNullException.ThrowIfNull(destination);
        ArgumentNullException.ThrowIfNull(hostAgreementPrivateKey);
        ArgumentNullException.ThrowIfNull(clientSigningPublicKey);
        ValidateContext(encrypted, destination, jobId, clientId, hostId, settings);

        var magic = new byte[Magic.Length];
        await encrypted.ReadExactlyAsync(magic, cancellationToken);
        if (!CryptographicOperations.FixedTimeEquals(magic, Magic))
        {
            throw new InvalidDataException("Encrypted job header is invalid.");
        }

        var publicKeyLengthBuffer = new byte[2];
        await encrypted.ReadExactlyAsync(publicKeyLengthBuffer, cancellationToken);
        var publicKeyLength = BinaryPrimitives.ReadUInt16BigEndian(publicKeyLengthBuffer);
        if (publicKeyLength is 0 or > MaxPublicKeyBytes)
        {
            throw new InvalidDataException("Ephemeral agreement key length is invalid.");
        }

        var ephemeralPublicKey = new byte[publicKeyLength];
        await encrypted.ReadExactlyAsync(ephemeralPublicKey, cancellationToken);
        var salt = new byte[SaltSize];
        await encrypted.ReadExactlyAsync(salt, cancellationToken);
        var noncePrefix = new byte[NoncePrefixSize];
        await encrypted.ReadExactlyAsync(noncePrefix, cancellationToken);

        using var hostPrivate = ECDiffieHellman.Create();
        hostPrivate.ImportPkcs8PrivateKey(hostAgreementPrivateKey, out var privateKeyBytesRead);
        if (privateKeyBytesRead != hostAgreementPrivateKey.Length)
        {
            throw new InvalidDataException("Host agreement key has trailing data.");
        }

        using var ephemeral = ECDiffieHellman.Create();
        ephemeral.ImportSubjectPublicKeyInfo(ephemeralPublicKey, out var ephemeralBytesRead);
        if (ephemeralBytesRead != ephemeralPublicKey.Length)
        {
            throw new InvalidDataException("Ephemeral agreement key has trailing data.");
        }

        var context = BuildContext(jobId, clientId, hostId, settings);
        var key = hostPrivate.DeriveKeyFromHash(ephemeral.PublicKey, HashAlgorithmName.SHA256, salt, context);

        try
        {
            using var aes = new AesGcm(key, TagSize);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var inputBuffer = new byte[ProtocolConstants.EncryptionChunkBytes];
            var outputBuffer = new byte[inputBuffer.Length];
            var tag = new byte[TagSize];
            long totalBytes = 0;
            ulong sequence = 0;

            while (true)
            {
                var lengthBuffer = new byte[4];
                await encrypted.ReadExactlyAsync(lengthBuffer, cancellationToken);
                var count = BinaryPrimitives.ReadInt32BigEndian(lengthBuffer);
                if (count == 0)
                {
                    break;
                }

                if (count is < 0 or > ProtocolConstants.EncryptionChunkBytes || totalBytes + count > ProtocolConstants.MaxPrintJobBytes)
                {
                    throw new InvalidDataException("Encrypted print chunk length is invalid.");
                }

                await encrypted.ReadExactlyAsync(inputBuffer.AsMemory(0, count), cancellationToken);
                await encrypted.ReadExactlyAsync(tag, cancellationToken);
                var nonce = BuildNonce(noncePrefix, sequence);
                var aad = BuildChunkAad(context, sequence, count);
                aes.Decrypt(nonce, inputBuffer.AsSpan(0, count), tag, outputBuffer.AsSpan(0, count), aad);

                hash.AppendData(outputBuffer, 0, count);
                await destination.WriteAsync(outputBuffer.AsMemory(0, count), cancellationToken);
                totalBytes += count;
                sequence++;
            }

            var footer = new byte[8];
            await encrypted.ReadExactlyAsync(footer, cancellationToken);
            var expectedLength = BinaryPrimitives.ReadInt64BigEndian(footer);
            var expectedHash = new byte[Sha256Size];
            await encrypted.ReadExactlyAsync(expectedHash, cancellationToken);
            var signatureLengthBuffer = new byte[2];
            await encrypted.ReadExactlyAsync(signatureLengthBuffer, cancellationToken);
            var signatureLength = BinaryPrimitives.ReadUInt16BigEndian(signatureLengthBuffer);
            if (signatureLength is 0 or > MaxSignatureBytes)
            {
                throw new InvalidDataException("Client signature length is invalid.");
            }

            var signature = new byte[signatureLength];
            await encrypted.ReadExactlyAsync(signature, cancellationToken);
            var actualHash = hash.GetHashAndReset();
            if (expectedLength != totalBytes || !CryptographicOperations.FixedTimeEquals(expectedHash, actualHash))
            {
                throw new InvalidDataException("Print job length or checksum does not match.");
            }

            using var signingPublic = ECDsa.Create();
            signingPublic.ImportSubjectPublicKeyInfo(clientSigningPublicKey, out var signingKeyBytesRead);
            if (signingKeyBytesRead != clientSigningPublicKey.Length)
            {
                throw new InvalidDataException("Client signing key has trailing data.");
            }

            var signatureInput = BuildSignatureInput(context, totalBytes, actualHash);
            if (!signingPublic.VerifyData(signatureInput, signature, HashAlgorithmName.SHA256))
            {
                throw new CryptographicException("Print job signature is invalid.");
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static void ValidateContext(Stream input, Stream output, Guid jobId, string clientId, string hostId, PrintSettings? settings)
    {
        if (!input.CanRead)
        {
            throw new ArgumentException("Input stream must be readable.", nameof(input));
        }

        if (!output.CanWrite)
        {
            throw new ArgumentException("Output stream must be writable.", nameof(output));
        }

        if (jobId == Guid.Empty)
        {
            throw new ArgumentException("Job ID must not be empty.", nameof(jobId));
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentException.ThrowIfNullOrWhiteSpace(hostId);
        settings?.Validate();
    }

    private static async Task<int> ReadChunkAsync(Stream source, byte[] buffer, CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await source.ReadAsync(buffer.AsMemory(total, buffer.Length - total), cancellationToken);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    private static byte[] BuildNonce(byte[] prefix, ulong sequence)
    {
        var nonce = new byte[NonceSize];
        prefix.CopyTo(nonce, 0);
        BinaryPrimitives.WriteUInt64BigEndian(nonce.AsSpan(NoncePrefixSize), sequence);
        return nonce;
    }

    private static byte[] BuildContext(Guid jobId, string clientId, string hostId, PrintSettings? settings)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer, Encoding.UTF8, leaveOpen: true);
        writer.Write(jobId.ToByteArray());
        writer.Write(clientId);
        writer.Write(hostId);
        writer.Write(ProtocolConstants.CurrentVersion);
        writer.Write(settings is not null);
        if (settings is not null)
        {
            writer.Write(settings.PaperSize);
            writer.Write((int)settings.Orientation);
            writer.Write(settings.Copies);
            writer.Write((int)settings.Duplex);
        }
        writer.Flush();
        return buffer.ToArray();
    }

    private static byte[] BuildChunkAad(byte[] context, ulong sequence, int count)
    {
        var aad = new byte[context.Length + sizeof(ulong) + sizeof(int)];
        context.CopyTo(aad, 0);
        BinaryPrimitives.WriteUInt64BigEndian(aad.AsSpan(context.Length), sequence);
        BinaryPrimitives.WriteInt32BigEndian(aad.AsSpan(context.Length + sizeof(ulong)), count);
        return aad;
    }

    private static byte[] BuildSignatureInput(byte[] context, long totalBytes, byte[] hash)
    {
        var input = new byte[context.Length + sizeof(long) + hash.Length];
        context.CopyTo(input, 0);
        BinaryPrimitives.WriteInt64BigEndian(input.AsSpan(context.Length), totalBytes);
        hash.CopyTo(input, context.Length + sizeof(long));
        return input;
    }
}
