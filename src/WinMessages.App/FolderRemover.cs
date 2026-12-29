using System.IO;
using System.Runtime.InteropServices;
using WinMessages.Core;

namespace WinMessages.App;

public enum RemovalResult
{
    /// <summary>La carpeta ya no está.</summary>
    Done,

    /// <summary>No cabe en la Papelera, o esa unidad no tiene. No se ha borrado nada.</summary>
    DoesNotFit,

    /// <summary>Windows no ha podido con todo: un archivo en uso o sin permiso.</summary>
    Incomplete,
}

/// <summary>Borra una carpeta que el usuario ha confirmado.</summary>
public interface IFolderRemover
{
    /// <summary>Por qué esa carpeta no se puede borrar desde el programa, o <c>null</c> si se puede.</summary>
    string? Check(string path);

    Task<RemovalResult> RemoveAsync(string path, bool toRecycleBin);
}

/// <summary>
/// Único archivo que borra carpetas del usuario, aprobado por él: una cada vez, después de confirmarla y nunca como administrador.
/// Lo hace Windows, como en el Explorador. Los enlaces de dentro se quitan sin tocar aquello a lo que apuntan.
/// </summary>
public sealed class FolderRemover : IFolderRemover
{
    private const uint Silent = 0x0004;
    private const uint NoConfirmation = 0x0010;
    private const uint AllowUndo = 0x0040;
    private const uint NoErrorWindow = 0x0400;
    private const uint NoConnectedElements = 0x2000;
    private const uint RecycleOnDelete = 0x00080000;
    private const uint EarlyFailure = 0x00100000;

    private readonly FolderGuard guard = FolderGuard.ForThisComputer();

    public string? Check(string path) => Environment.IsPrivilegedProcess
        ? Tr("Como administrador no se borra nada. Abre el programa de la forma normal.")
        : guard.Check(path);

    public Task<RemovalResult> RemoveAsync(string path, bool toRecycleBin)
    {
        // Las funciones del Explorador exigen un hilo de este tipo. Aparte, para no parar la ventana.
        var completion = new TaskCompletionSource<RemovalResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                completion.SetResult(Remove(path, toRecycleBin));
            }
            catch (Exception error)
            {
                completion.SetException(error);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    private RemovalResult Remove(string path, bool toRecycleBin)
    {
        // Otra vez, justo antes: la carpeta puede haber cambiado desde que se preguntó.
        if (Check(path) is { } reason)
        {
            throw new InvalidOperationException(reason);
        }

        var watcher = new DeletionWatcher(toRecycleBin);
        var operation = (IFileOperation)new FileOperation();
        try
        {
            operation.SetOperationFlags(Silent | NoConfirmation | NoErrorWindow | NoConnectedElements | EarlyFailure | (toRecycleBin ? AllowUndo | RecycleOnDelete : 0));
            Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(path, 0, typeof(IShellItem).GUID, out var item));
            operation.DeleteItem(item, watcher);
            var code = operation.PerformOperations();
            operation.GetAnyOperationsAborted(out var isAborted);
            return watcher.DoesNotFit ? RemovalResult.DoesNotFit
                : code < 0 || isAborted || Directory.Exists(path) ? RemovalResult.Incomplete
                : RemovalResult.Done;
        }
        finally
        {
            Marshal.FinalReleaseComObject(operation);
        }
    }

    /// <summary>Windows avisa antes de borrar cada elemento. Si no puede ir a la Papelera, se le dice que no: nunca se borra del todo sin pedirlo.</summary>
    private sealed class DeletionWatcher(bool toRecycleBin) : IFileOperationProgressSink
    {
        private const uint CanRecycle = 0x80;
        private const int Ok = 0;
        private const int Abort = unchecked((int)0x80004004);

        public bool DoesNotFit { get; private set; }

        public int PreDeleteItem(uint flags, IShellItem item)
        {
            if (!toRecycleBin || (flags & CanRecycle) != 0)
            {
                return Ok;
            }

            DoesNotFit = true;
            return Abort;
        }

        public int StartOperations() => Ok;
        public int FinishOperations(int result) => Ok;
        public int PreRenameItem(uint flags, nint item, nint name) => Ok;
        public int PostRenameItem(uint flags, nint item, nint name, int result, nint created) => Ok;
        public int PreMoveItem(uint flags, nint item, nint folder, nint name) => Ok;
        public int PostMoveItem(uint flags, nint item, nint folder, nint name, int result, nint created) => Ok;
        public int PreCopyItem(uint flags, nint item, nint folder, nint name) => Ok;
        public int PostCopyItem(uint flags, nint item, nint folder, nint name, int result, nint created) => Ok;
        public int PostDeleteItem(uint flags, nint item, int result, nint created) => Ok;
        public int PreNewItem(uint flags, nint folder, nint name) => Ok;
        public int PostNewItem(uint flags, nint folder, nint name, nint template, uint attributes, int result, nint created) => Ok;
        public int UpdateProgress(uint total, uint done) => Ok;
        public int ResetTimer() => Ok;
        public int PauseTimer() => Ok;
        public int ResumeTimer() => Ok;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(string path, nint context, in Guid type, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

    [ComImport, Guid("3ad05575-8857-4850-9277-11b85bdb8e09")]
    private class FileOperation;

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem;

    // El orden es el de Windows. Solo se usan tres; los demás ocupan su lugar.
    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        void Advise();
        void Unadvise();
        void SetOperationFlags(uint flags);
        void SetProgressMessage();
        void SetProgressDialog();
        void SetProperties();
        void SetOwnerWindow();
        void ApplyPropertiesToItem();
        void ApplyPropertiesToItems();
        void RenameItem();
        void RenameItems();
        void MoveItem();
        void MoveItems();
        void CopyItem();
        void CopyItems();
        void DeleteItem(IShellItem item, IFileOperationProgressSink watcher);
        void DeleteItems();
        void NewItem();
        [PreserveSig]
        int PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool isAborted);
    }

    [ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperationProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int result);
        [PreserveSig] int PreRenameItem(uint flags, nint item, nint name);
        [PreserveSig] int PostRenameItem(uint flags, nint item, nint name, int result, nint created);
        [PreserveSig] int PreMoveItem(uint flags, nint item, nint folder, nint name);
        [PreserveSig] int PostMoveItem(uint flags, nint item, nint folder, nint name, int result, nint created);
        [PreserveSig] int PreCopyItem(uint flags, nint item, nint folder, nint name);
        [PreserveSig] int PostCopyItem(uint flags, nint item, nint folder, nint name, int result, nint created);
        [PreserveSig] int PreDeleteItem(uint flags, IShellItem item);
        [PreserveSig] int PostDeleteItem(uint flags, nint item, int result, nint created);
        [PreserveSig] int PreNewItem(uint flags, nint folder, nint name);
        [PreserveSig] int PostNewItem(uint flags, nint folder, nint name, nint template, uint attributes, int result, nint created);
        [PreserveSig] int UpdateProgress(uint total, uint done);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }
}
