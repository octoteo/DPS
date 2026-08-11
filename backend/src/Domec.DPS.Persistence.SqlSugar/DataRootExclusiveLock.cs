using System.Security.Cryptography;
using System.Text;

namespace Domec.DPS.Persistence.SqlSugar;

public sealed class DataRootExclusiveLock : IDisposable
{
    public const string LockFileName = ".dps-data-root.lock";

    private readonly FileStream _stream;
    private readonly NamedMutexLease? _namedMutex;
    private int _disposed;

    private DataRootExclusiveLock(
        string dataRoot,
        FileStream stream,
        NamedMutexLease? namedMutex)
    {
        DataRoot = dataRoot;
        _stream = stream;
        _namedMutex = namedMutex;
    }

    public string DataRoot { get; }

    public static DataRootExclusiveLock Acquire(string dataRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataRoot);
        var fullPath = Canonicalize(dataRoot);
        Directory.CreateDirectory(fullPath);
        var lockPath = Path.Combine(fullPath, LockFileName);
        NamedMutexLease? namedMutex = null;

        try
        {
            namedMutex = OperatingSystem.IsWindows()
                ? NamedMutexLease.Acquire(CreateMutexName(fullPath))
                : null;
            var stream = new FileStream(
                lockPath,
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None,
                bufferSize: 1,
                FileOptions.None);
            return new DataRootExclusiveLock(fullPath, stream, namedMutex);
        }
        catch (IOException exception)
        {
            namedMutex?.Dispose();
            throw new DataRootLockUnavailableException(fullPath, exception);
        }
    }

    public static bool IsLockFile(string path) =>
        string.Equals(Path.GetFileName(path), LockFileName, StringComparison.OrdinalIgnoreCase);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _stream.Dispose();
        _namedMutex?.Dispose();
    }

    private static string Canonicalize(string dataRoot)
    {
        var fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataRoot));
        return OperatingSystem.IsWindows() ? fullPath.ToUpperInvariant() : fullPath;
    }

    private static string CreateMutexName(string canonicalDataRoot)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalDataRoot)));
        return $"Global\\Domec.DPS.DataRoot.{hash}";
    }

    private sealed class NamedMutexLease : IDisposable
    {
        private readonly ManualResetEventSlim _release = new(initialState: false);
        private readonly Thread _ownerThread;

        private NamedMutexLease(string mutexName)
        {
            var acquired = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _ownerThread = new Thread(() => OwnMutex(mutexName, acquired))
            {
                IsBackground = true,
                Name = "DPS data-root mutex owner",
            };
            _ownerThread.Start();
            if (!acquired.Task.GetAwaiter().GetResult())
            {
                _release.Dispose();
                throw new IOException($"Named mutex '{mutexName}' is already owned by another process.");
            }
        }

        public static NamedMutexLease Acquire(string mutexName) => new(mutexName);

        public void Dispose()
        {
            _release.Set();
            _ownerThread.Join();
            _release.Dispose();
        }

        private void OwnMutex(string mutexName, TaskCompletionSource<bool> acquired)
        {
            using var mutex = new Mutex(initiallyOwned: false, mutexName);
            var ownsMutex = false;
            try
            {
                try
                {
                    ownsMutex = mutex.WaitOne(millisecondsTimeout: 0);
                }
                catch (AbandonedMutexException)
                {
                    ownsMutex = true;
                }

                acquired.TrySetResult(ownsMutex);
                if (ownsMutex)
                {
                    _release.Wait();
                }
            }
            catch (Exception exception)
            {
                acquired.TrySetException(exception);
            }
            finally
            {
                if (ownsMutex)
                {
                    mutex.ReleaseMutex();
                }
            }
        }
    }
}

public sealed class DataRootLockUnavailableException(string dataRoot, Exception innerException)
    : IOException($"DPS data root '{dataRoot}' is already in use by another process.", innerException)
{
    public string DataRoot { get; } = dataRoot;
}
