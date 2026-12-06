using System.Collections.Immutable;
using System.Globalization;
using System.Security.Cryptography;

namespace ServiceLib.Services;

internal enum DesktopThreatFeedResult
{
    Applied,
    InvalidManifest,
    InvalidSignature,
    InvalidPayload,
    InvalidDomains,
    NotCurrent,
    Replay,
    Revoked,
}

internal sealed record DesktopThreatFeedSnapshot(long Version, long ExpiresAtUnixSeconds, ImmutableArray<string> ExactDomains);

// Process-local admission only. Caller owns explicit import, independent trust provisioning,
// durable replay/revocation state (if needed), and whether to use these exact names in a core.
internal sealed class DesktopThreatFeedAdmission
{
    private const int MaxManifestBytes = 512;
    private const int MaxFeedBytes = 256 * 1024;
    private const int MaxRules = 4096;
    private const int MaxFutureSkewSeconds = 300;
    private const int MaxValiditySeconds = 30 * 24 * 60 * 60;
    private const string Schema = "dicode-threat-feed-v1";
    private const string P256CurveOid = "1.2.840.10045.3.1.7";
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private readonly object _gate = new();
    private readonly string _feedId;
    private readonly byte[] _pinnedPublicKey;
    private readonly TimeProvider _clock;
    private long _highestAcceptedVersion;
    private long _latestClock = long.MinValue;
    private DesktopThreatFeedSnapshot? _active;
    private bool _revoked;

    // The fingerprint is SHA-256 over DER SubjectPublicKeyInfo and must come from an
    // independent trusted source, not from either imported file or unverified metadata.
    internal DesktopThreatFeedAdmission(string feedId, ReadOnlySpan<byte> signerSpki,
        ReadOnlySpan<byte> trustedSignerSha256, TimeProvider? clock = null)
    {
        if (feedId.Length is < 1 or > 63 || !char.IsAsciiLetterLower(feedId[0]) ||
            feedId.Any(c => !char.IsAsciiLetterLower(c) && !char.IsAsciiDigit(c) && c != '-') ||
            signerSpki.Length is < 1 or > 256 || trustedSignerSha256.Length != 32)
        {
            throw new ArgumentException("Invalid threat-feed trust configuration.");
        }

        _pinnedPublicKey = signerSpki.ToArray();
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(_pinnedPublicKey), trustedSignerSha256))
        {
            throw new ArgumentException("Threat-feed signer does not match the independent pin.");
        }
        try
        {
            using var verifier = OpenVerifier(_pinnedPublicKey);
            if (verifier.ExportParameters(false).Curve.Oid.Value != P256CurveOid)
            {
                throw new ArgumentException("Only a named P-256 threat-feed signing key is accepted.");
            }
        }
        catch (CryptographicException ex)
        {
            throw new ArgumentException("Invalid threat-feed signing key.", ex);
        }
        _feedId = feedId;
        _clock = clock ?? TimeProvider.System;
    }

    internal DesktopThreatFeedSnapshot? Snapshot()
    {
        lock (_gate)
        {
            var now = ObserveClock();
            return !_revoked && _active is { } current && current.ExpiresAtUnixSeconds > now ? current : null;
        }
    }

    internal void RevokePinnedSigner()
    {
        lock (_gate)
        {
            _revoked = true;
            _active = null;
        }
    }

    // Only bounded bytes are copied; the same immutable-by-ownership copies are signed,
    // hashed, and parsed. A failed/stale import never replaces a still-trusted snapshot.
    internal DesktopThreatFeedResult Import(ReadOnlySpan<byte> manifest, ReadOnlySpan<byte> signature,
        ReadOnlySpan<byte> payload)
    {
        if (manifest.Length is < 1 or > MaxManifestBytes)
        {
            return DesktopThreatFeedResult.InvalidManifest;
        }
        if (signature.Length != 64)
        {
            return DesktopThreatFeedResult.InvalidSignature;
        }
        if (payload.Length is < 1 or > MaxFeedBytes)
        {
            return DesktopThreatFeedResult.InvalidPayload;
        }

        var signedBytes = manifest.ToArray();
        if (!TryParseManifest(signedBytes, out var announced))
        {
            return DesktopThreatFeedResult.InvalidManifest;
        }
        try
        {
            using var verifier = OpenVerifier(_pinnedPublicKey);
            if (!verifier.VerifyData(signedBytes, signature.ToArray(), HashAlgorithmName.SHA256,
                    DSASignatureFormat.IeeeP1363FixedFieldConcatenation))
            {
                return DesktopThreatFeedResult.InvalidSignature;
            }
        }
        catch (CryptographicException)
        {
            return DesktopThreatFeedResult.InvalidSignature;
        }

        var payloadBytes = payload.ToArray();
        if (payloadBytes.Length != announced.Length ||
            !CryptographicOperations.FixedTimeEquals(SHA256.HashData(payloadBytes), announced.PayloadSha256))
        {
            return DesktopThreatFeedResult.InvalidPayload;
        }
        if (!TryParseDomains(payloadBytes, out var domains))
        {
            return DesktopThreatFeedResult.InvalidDomains;
        }

        lock (_gate)
        {
            var now = ObserveClock();
            if (_revoked)
            {
                return DesktopThreatFeedResult.Revoked;
            }
            if (announced.Issued > now + MaxFutureSkewSeconds || announced.Expires <= now)
            {
                return DesktopThreatFeedResult.NotCurrent;
            }
            if (announced.Version <= _highestAcceptedVersion)
            {
                return DesktopThreatFeedResult.Replay;
            }

            _active = new(announced.Version, announced.Expires, domains);
            _highestAcceptedVersion = announced.Version;
            return DesktopThreatFeedResult.Applied;
        }
    }

    // Clock rollback in this instance must not resurrect an expired snapshot.
    private long ObserveClock() => _latestClock = Math.Max(_latestClock, _clock.GetUtcNow().ToUnixTimeSeconds());

    private bool TryParseManifest(byte[] bytes, out Manifest result)
    {
        result = default;
        if (bytes.Any(b => b != (byte)'\n' && (b < 33 || b > 126)))
        {
            return false;
        }
        // Exactly 7 LF-terminated ASCII fields: schema, feed ID, version, issued
        // UNIX seconds, expiry UNIX seconds, byte length, and lowercase SHA-256 hex.
        var fields = Encoding.ASCII.GetString(bytes).Split('\n');
        if (fields.Length != 8 || fields[7].Length != 0 || fields[0] != Schema || fields[1] != _feedId ||
            !TryPositiveCanonical(fields[2], out var version) ||
            !TryPositiveCanonical(fields[3], out var issued) ||
            !TryPositiveCanonical(fields[4], out var expires) ||
            expires <= issued || expires - issued > MaxValiditySeconds ||
            !TryPositiveCanonical(fields[5], out var length) || length > MaxFeedBytes ||
            fields[6].Length != 64 || fields[6].Any(c => !char.IsAsciiDigit(c) && c is not (>= 'a' and <= 'f')))
        {
            return false;
        }
        result = new(version, issued, expires, (int)length, Convert.FromHexString(fields[6]));
        return true;
    }

    private static bool TryPositiveCanonical(string value, out long number) =>
        long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number) &&
        number > 0 && value == number.ToString(CultureInfo.InvariantCulture);

    private static ECDsa OpenVerifier(byte[] key)
    {
        var verifier = ECDsa.Create();
        try
        {
            verifier.ImportSubjectPublicKeyInfo(key, out var read);
            if (read != key.Length)
            {
                throw new CryptographicException("Trailing data in threat-feed public key.");
            }
            return verifier;
        }
        catch
        {
            verifier.Dispose();
            throw;
        }
    }

    private static bool TryParseDomains(byte[] bytes, out ImmutableArray<string> result)
    {
        result = [];
        string text;
        try
        {
            text = StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return false;
        }

        var rest = text.AsSpan();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var domains = ImmutableArray.CreateBuilder<string>();
        var idn = new IdnMapping { UseStd3AsciiRules = true, AllowUnassigned = false };
        while (!rest.IsEmpty)
        {
            var delimiter = rest.IndexOf('\n');
            var line = delimiter < 0 ? rest : rest[..delimiter];
            rest = delimiter < 0 ? [] : rest[(delimiter + 1)..];
            if (domains.Count >= MaxRules || !TryNormalizeExactDomain(line, idn, out var name) || !seen.Add(name))
            {
                return false;
            }
            domains.Add(name);
        }

        if (domains.Count == 0)
        {
            return false;
        }
        result = domains.ToImmutable();
        return true;
    }

    private static bool TryNormalizeExactDomain(ReadOnlySpan<char> input, IdnMapping idn, out string name)
    {
        name = string.Empty;
        if (input.Length is < 1 or > 253)
        {
            return false;
        }
        // No wildcards, scripts/URLs, whitespace, alternate separators or control code points.
        // Return an exact DNS name only, never a regex, suffix rule or connection directive.
        foreach (var rune in input.EnumerateRunes())
        {
            if (rune.Value is '.' or '-')
            {
                continue;
            }
            if (!Rune.IsLetterOrDigit(rune) && Rune.GetUnicodeCategory(rune) is not
                (UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark))
            {
                return false;
            }
        }

        try
        {
            name = idn.GetAscii(input.ToString()).ToLowerInvariant();
            if (name.Length > 253 || IPAddress.TryParse(name, out _) ||
                !string.Equals(idn.GetAscii(idn.GetUnicode(name)), name, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }
        catch (ArgumentException)
        {
            return false;
        }

        var labels = name.Split('.');
        return labels.Length >= 2 && !char.IsAsciiDigit(labels[^1].FirstOrDefault()) &&
            labels.All(l => l.Length is >= 1 and <= 63 && l[0] != '-' && l[^1] != '-' &&
                l.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-'));
    }

    private readonly record struct Manifest(long Version, long Issued, long Expires, int Length, byte[] PayloadSha256);
}
