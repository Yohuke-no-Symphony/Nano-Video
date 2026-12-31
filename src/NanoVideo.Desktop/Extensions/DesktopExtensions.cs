using System.Text.Json;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Extensions;

internal sealed class DesktopExtensions : IDisposable
{
    private readonly string directory;
    private readonly string permissions;
    private readonly Dictionary<string, string> grants = [];
    private readonly Dictionary<string, (DesktopExtensionRegistry Registry, IDesktopExtension Instance,
        DesktopExtensionLoader Loader, DesktopExtensionPackage Package)> loaded = [];
    private readonly Dictionary<string, string> errors = [];

    internal DesktopExtensions(string home)
    {
        directory = Path.Combine(home, "DesktopExtensions");
        permissions = Path.Combine(home, "desktop-extensions.json");
        var skip = Environment.GetEnvironmentVariable("NANOVIDEO_SKIP_EXTENSIONS") == "1";
        if (!File.Exists(permissions))
        {
            return;
        }
        try
        {
            var saved = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllBytes(permissions)) ?? [];
            foreach (var (id, digest) in saved.Where(item => DesktopExtensionPackage.ValidId(item.Key)))
            {
                grants[id] = digest;
            }
            if (skip)
            {
                return;
            }
            foreach (var id in grants.Keys.ToArray())
            {
                try
                {
                    var package = Inspect(id);
                    if (Authorized(id))
                    {
                        Activate(package);
                    }
                }
                catch (Exception error)
                {
                    errors[id] = error.GetBaseException().Message;
                }
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            errors[permissions] = error.Message;
        }
    }

    public event Action? Changed;
    public IEnumerable<DesktopExtensionRegistry> Active => loaded.Values.Select(item => item.Registry);
    public IReadOnlyDictionary<string, string> Errors => errors;
    public bool HasInspectors => Active.Any(registry => registry.Inspectors.Count > 0);
    public bool Handles(InspectorBinding binding) => Active.Any(registry => registry.Handles(binding));
    public bool Enabled(string id) => loaded.ContainsKey(id);
    public bool Authorized(string id) => grants.ContainsKey(id);
    internal DesktopExtensionPackage? Running(string id) => loaded.GetValueOrDefault(id).Package;

    internal DesktopExtensionPackage Inspect(string id)
    {
        var package = Read(id);
        if (grants.TryGetValue(id, out var digest) && digest != package.Digest)
        {
            Revoke(id);
            errors[id] = UiLanguage.Get("DesktopExtensionChanged");
        }
        return package;
    }

    public IEnumerable<string> Installed => grants.Keys.Union(!Directory.Exists(directory) ? [] :
        Directory.EnumerateDirectories(directory).Select(Path.GetFileName).OfType<string>()
            .Where(DesktopExtensionPackage.ValidId)).Order();

    public DesktopExtensionPackage Read(string id)
    {
        if (!DesktopExtensionPackage.ValidId(id))
        {
            throw new InvalidDataException(id);
        }
        var package = DesktopExtensionPackage.Read(Path.Combine(directory, id, DesktopExtensionPackage.MANIFEST));
        return package.Manifest.Id == id ? package : throw new InvalidDataException(id);
    }

    public void Install(DesktopExtensionPackage package)
    {
        var id = package.Manifest.Id;
        var root = Path.Combine(directory, id);
        Directory.CreateDirectory(root);
        if (new DirectoryInfo(root).LinkTarget is not null)
        {
            throw new InvalidDataException(id);
        }
        Disable(id);
        foreach (var (name, bytes) in package.Files)
        {
            Write(Path.Combine(root, name), bytes);
        }
        Changed?.Invoke();
    }

    private static void Write(string path, byte[] bytes)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    public void Authorize(string id, string digest)
    {
        var package = Read(id);
        if (package.Digest != digest)
        {
            throw new InvalidDataException(id);
        }
        Disable(id);
        Activate(package);
        try
        {
            grants[id] = digest;
            Write(permissions, JsonSerializer.SerializeToUtf8Bytes(grants));
        }
        catch
        {
            grants.Remove(id);
            Unload(id);
            throw;
        }
        Changed?.Invoke();
    }

    private void Activate(DesktopExtensionPackage package)
    {
        var loader = new DesktopExtensionLoader(package);
        var id = package.Manifest.Id;
        IDesktopExtension? instance = null;
        try
        {
            var type = loader.LoadMain().GetType(package.Manifest.EntryType, throwOnError: true)!;
            instance = Activator.CreateInstance(type) as IDesktopExtension ?? throw new InvalidDataException(type.FullName);
            var registry = new DesktopExtensionRegistry(id);
            instance.Register(registry);
            loaded.Add(id, (registry, instance, loader, package));
            errors.Remove(id);
        }
        catch
        {
            instance?.Dispose();
            loader.Unload();
            throw;
        }
    }

    public void Disable(string id)
    {
        try
        {
            Revoke(id);
        }
        finally
        {
            Unload(id);
        }
    }

    private void Revoke(string id)
    {
        if (!grants.Remove(id, out var previous))
        {
            return;
        }
        try
        {
            Write(permissions, JsonSerializer.SerializeToUtf8Bytes(grants));
        }
        catch
        {
            grants[id] = previous;
            throw;
        }
    }

    private void Unload(string id)
    {
        if (!loaded.Remove(id, out var extension))
        {
            return;
        }
        try
        {
            Changed?.Invoke();
        }
        finally
        {
            try
            {
                extension.Instance.Dispose();
            }
            finally
            {
                extension.Loader.Unload();
            }
        }
    }

    public void Dispose()
    {
        foreach (var id in loaded.Keys.ToArray())
        {
            Unload(id);
        }
    }
}
