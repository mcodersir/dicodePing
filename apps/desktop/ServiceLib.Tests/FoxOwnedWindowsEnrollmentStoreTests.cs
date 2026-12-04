using System.Buffers.Binary;
using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Text;
using ServiceLib.Services;
using Xunit;

namespace ServiceLib.Tests;

public sealed class FoxOwnedWindowsEnrollmentStoreTests
{
    [Fact]
    public async Task PrivateWireRequiresExactResponseAndZeroExit()
    {
        using var request = new MemoryStream();
        byte[] response = Frame("DFI1", [1, 2, 3]);
        byte[] body = await FoxOwnedWindowsEnrollmentStore.ExchangeAsync(request, new MemoryStream(response),
            [7, 8], _ => Task.FromResult(0), CancellationToken.None);
        Assert.Equal(Frame("DFE1", [7, 8]), request.ToArray());
        Assert.Equal(new byte[] { 1, 2, 3 }, body);

        foreach (byte[] bad in new[] { Frame("DFE1", [1]), response[..^1], [.. response, 0],
            Frame("DFI1", []), Frame("DFI1", new byte[32769]) })
            await Assert.ThrowsAnyAsync<IOException>(() => FoxOwnedWindowsEnrollmentStore.ExchangeAsync(
                new MemoryStream(), new MemoryStream(bad), [7], _ => Task.FromResult(0), CancellationToken.None));
        await Assert.ThrowsAnyAsync<IOException>(() => FoxOwnedWindowsEnrollmentStore.ExchangeAsync(
            new MemoryStream(), new MemoryStream(response), [7], _ => Task.FromResult(1), CancellationToken.None));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => FoxOwnedWindowsEnrollmentStore.ExchangeAsync(
            new MemoryStream(), new MemoryStream(response), [7], _ => Task.FromResult(0), canceled.Token));
    }

    [Fact]
    public void StrictWireIdentityRequiresUsableMatchingP256AndNoRoutingOverrides()
    {
        DateTimeOffset now = DateTimeOffset.FromUnixTimeSeconds(1800000000);
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var different = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var unsupported = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        string cert = Certificate(signer, now, now.AddDays(365));
        string fixture = Identity(cert, signer.ExportPkcs8PrivateKeyPem(), now);
        bool Valid(string s) => FoxOwnedWindowsEnrollmentStore.ValidIdentity(Encoding.ASCII.GetBytes(s), now);
        Assert.True(Valid(fixture));
        Assert.False(Valid(fixture + "device_id = 'duplicate'\n"));
        Assert.False(Valid(fixture.Replace("gateway_proxy = ''", "gateway_proxy = 'unapproved'")));
        Assert.False(Valid(fixture.Replace("162.16.0.2/32", "127.0.0.1")));
        Assert.False(Valid(Identity(cert, different.ExportPkcs8PrivateKeyPem(), now)));
        Assert.False(Valid(Identity(Certificate(signer, now, now.AddDays(6)), signer.ExportPkcs8PrivateKeyPem(), now)));
        Assert.False(Valid(Identity(Certificate(unsupported, now, now.AddDays(365)), unsupported.ExportPkcs8PrivateKeyPem(), now)));
    }

    private static byte[] Frame(string magic, byte[] payload)
    {
        byte[] result = new byte[8 + payload.Length];
        Encoding.ASCII.GetBytes(magic).CopyTo(result, 0);
        BinaryPrimitives.WriteInt32BigEndian(result.AsSpan(4), payload.Length);
        payload.CopyTo(result, 8);
        return result;
    }

    private static string Identity(string cert, string key, DateTimeOffset issued)
    {
        string zero = Convert.ToBase64String(new byte[32]);
        return $"""
            device_id = 'fixture-id'
            access_token = 'synthetic-only'
            cert_pem = '''
            {cert}
            '''
            key_pem = '''
            {key}
            '''
            cert_issued_at = {issued.ToUnixTimeSeconds()}
            ipv4 = '162.16.0.2/32'
            ipv6 = '2606:4700::2/128'
            wg_private_key = '{zero}'
            wg_peer_public_key = '{zero}'
            client_id = 'AAAA'
            organization = ''
            gateway_proxy = ''
            assigned_endpoint = ''
            """ + "\n";
    }

    private static string Certificate(ECDsa key, DateTimeOffset issued, DateTimeOffset expiry)
    {
        var alg = new AsnWriter(AsnEncodingRules.DER);
        using (alg.PushSequence()) alg.WriteObjectIdentifier("1.2.840.10045.4.3.2");
        var tbs = new AsnWriter(AsnEncodingRules.DER);
        using (tbs.PushSequence())
        {
            using (tbs.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0, true))) tbs.WriteInteger(2);
            tbs.WriteInteger(0);
            tbs.WriteEncodedValue(alg.Encode());
            using (tbs.PushSequence()) { }
            using (tbs.PushSequence())
            {
                tbs.WriteUtcTime(issued);
                tbs.WriteUtcTime(expiry);
            }
            using (tbs.PushSequence()) { }
            tbs.WriteEncodedValue(key.ExportSubjectPublicKeyInfo());
        }

        var result = new AsnWriter(AsnEncodingRules.DER);
        using (result.PushSequence())
        {
            result.WriteEncodedValue(tbs.Encode());
            result.WriteEncodedValue(alg.Encode());
            result.WriteBitString(key.SignData(tbs.Encode(), HashAlgorithmName.SHA256,
                DSASignatureFormat.Rfc3279DerSequence));
        }
        return PemEncoding.WriteString("CERTIFICATE", result.Encode());
    }
}
