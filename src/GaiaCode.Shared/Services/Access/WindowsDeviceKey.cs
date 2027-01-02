using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace GaiaCode.Services;

/// <summary>Only the public point and signatures leave the per-user key storage provider.</summary>
[SupportedOSPlatform("windows")]
public sealed record WindowsDeviceKey(Guid Handle, bool Hardware)
{
    private string Name => "GAIA-Code-" + Handle.ToString("N");
    private CngProvider Provider => Hardware
        ? new CngProvider("Microsoft Platform Crypto Provider")
        : CngProvider.MicrosoftSoftwareKeyStorageProvider;

    public static WindowsDeviceKey Create()
    {
        try
        {
            return Create(true);
        }
        catch (CryptographicException)
        {
            return Create(false);
        }
    }

    private static WindowsDeviceKey Create(bool hardware)
    {
        var device = new WindowsDeviceKey(Guid.NewGuid(), hardware);
        using var key = CngKey.Create(CngAlgorithm.ECDsaP256, device.Name, new CngKeyCreationParameters
        {
            Provider = device.Provider,
            ExportPolicy = CngExportPolicies.None,
            KeyUsage = CngKeyUsages.Signing
        });
        if (key.ExportPolicy != CngExportPolicies.None || key.IsMachineKey)
        {
            key.Delete();
            throw new CryptographicException("A non-exportable per-user key is required.");
        }
        return device;
    }

    public byte[] PublicPoint()
    {
        using var key = CngKey.Open(Name, Provider);
        using var signer = new ECDsaCng(key);
        var point = signer.ExportParameters(false).Q;
        if (point.X is not { Length: 32 } x || point.Y is not { Length: 32 } y)
            throw new CryptographicException("Expected a P-256 public key.");
        return [4, .. x, .. y];
    }

    public byte[] Sign(byte[] bytes)
    {
        using var key = CngKey.Open(Name, Provider);
        using var signer = new ECDsaCng(key);
        return signer.SignData(bytes, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    public void Delete()
    {
        if (!CngKey.Exists(Name, Provider)) return;
        using var key = CngKey.Open(Name, Provider);
        key.Delete();
    }
}
