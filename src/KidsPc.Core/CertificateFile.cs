using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace KidsPc.Core;

/// <summary>
/// Keeps the control page's certificate, with its key, in page.pfx. The folder protects it, so it has no
/// password. Use it from one thread, apart from <see cref="Current"/>.
/// </summary>
public sealed class CertificateFile(string folder, TimeProvider clock, LogFile log) : IDisposable
{
    private readonly string _file = Path.Combine(folder, "page.pfx");
    private readonly RepeatLog _log = new(clock, log);

    // A connection may still be using a replaced one, so all are kept until the end. They are few.
    private readonly List<X509Certificate2> _loaded = [];
    private volatile X509Certificate2? _current;
    private DateTime? _readVersion;

    /// <summary>Null until there is one.</summary>
    public X509Certificate2? Current => _current;

    /// <summary>
    /// Reads the file again if it has changed, and makes a new certificate if there is none that will do. If
    /// that cannot be saved, it is used all the same.
    /// </summary>
    /// <param name="address">The PC's address, asked for only if a new certificate is needed. Null if there is none now.</param>
    public void Refresh(Func<IPAddress?> address)
    {
        Read();
        if (_current is { } current && !PageCertificate.NeedsNew(current, clock.GetUtcNow()))
            return;
        if (address() is not { } own)
        {
            _log.Write("A certificate is needed, but this PC has no address on a network yet.");
            return;
        }

        var made = Make(own);
        try
        {
            Save(made);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log.Write($"The certificate could not be saved, so the next start makes another: {e.Message}");
        }
    }

    /// <summary>Makes and saves a new certificate unless the saved one is for this address and still good.</summary>
    public void EnsureFor(IPAddress address)
    {
        Read();
        if (_current is { } current && PageCertificate.IsFor(current, address)
            && !PageCertificate.NeedsNew(current, clock.GetUtcNow()))
            return;
        Save(Make(address));
    }

    /// <summary>Also deletes the key files that Windows made while they were loaded.</summary>
    public void Dispose()
    {
        _current = null;
        _loaded.ForEach(c => c.Dispose());
        _loaded.Clear();
    }

    private void Read()
    {
        if (!File.Exists(_file))
            return;
        var version = File.GetLastWriteTimeUtc(_file);
        if (version == _readVersion)
            return;
        var content = File.ReadAllBytes(_file);
        _readVersion = version;
        try
        {
            Use(content);
        }
        catch (CryptographicException e)
        {
            _log.Write($"The saved certificate cannot be read: {e.Message}");
        }
    }

    private byte[] Make(IPAddress address)
    {
        using var made = PageCertificate.Create(address, clock.GetUtcNow());
        var content = made.ExportPkcs12(Pkcs12ExportPbeParameters.Pbes2Aes256Sha256, password: null);
        Use(content);
        log.Write("Made a new certificate for the control page. Each phone will warn about it once.");
        return content;
    }

    private void Use(byte[] content)
    {
        // Windows' TLS needs the key in a key file. Without PersistKeySet, disposing the certificate deletes it.
        var loaded = X509CertificateLoader.LoadPkcs12(content, password: null, X509KeyStorageFlags.MachineKeySet);
        if (!loaded.HasPrivateKey)
        {
            loaded.Dispose();
            throw new CryptographicException("It has no key.");
        }
        _loaded.Add(loaded);
        _current = loaded;
    }

    private void Save(byte[] content)
    {
        var temporary = _file + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write))
        {
            stream.Write(content);
            stream.Flush(flushToDisk: true);
        }
        File.Move(temporary, _file, overwrite: true);
        _readVersion = File.GetLastWriteTimeUtc(_file);
    }
}
