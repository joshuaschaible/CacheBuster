using System;
using System.IO;
using System.Runtime.InteropServices;

namespace CacheBuster
{
    internal static class RecycleBin
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        private static extern void SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, out IntPtr item);

        [ComImport, Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOperation
        {
            // Keep unused methods in their original vtable slots.
            void Advise(); void Unadvise(); void SetOperationFlags(uint flags); void SetProgressMessage();
            void SetProgressDialog(); void SetProperties(); void SetOwnerWindow(); void ApplyPropertiesToItem();
            void ApplyPropertiesToItems(); void RenameItem(); void RenameItems(); void MoveItem();
            void MoveItems(); void CopyItem(); void CopyItems();
            void DeleteItem(IntPtr item, [MarshalAs(UnmanagedType.Interface)] IRecycleSink sink);
            void DeleteItems(); void NewItem(); void PerformOperations();
            void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
        }

        public static void Move(string directory)
        {
            const uint recycleOnDelete = 0x80000, addUndoRecord = 0x20000000, earlyFailure = 0x100000;
            const uint silent = 4, noConfirm = 16, noErrorUI = 0x400, warnPermanent = 0x4000;
            Guid shellItem = new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");
            var type = Type.GetTypeFromCLSID(new Guid("3AD05575-8857-4850-9277-11B85BDB8E09"));
            var operation = (IFileOperation)Activator.CreateInstance(type);
            IntPtr item = IntPtr.Zero;
            try
            {
                SHCreateItemFromParsingName(directory, IntPtr.Zero, ref shellItem, out item);
                operation.SetOperationFlags(recycleOnDelete | addUndoRecord | earlyFailure | silent | noConfirm | noErrorUI | warnPermanent);
                var sink = new RecycleSink();
                operation.DeleteItem(item, sink);
                operation.PerformOperations();
                bool aborted;
                operation.GetAnyOperationsAborted(out aborted);
                if (aborted || !sink.Success || Directory.Exists(directory))
                    throw new IOException("Windows could not confirm that it recycled " + directory + ".");
            }
            finally
            {
                if (item != IntPtr.Zero) Marshal.Release(item);
                Marshal.FinalReleaseComObject(operation);
            }
        }
    }

    [ComVisible(true), Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IRecycleSink
    {
        void StartOperations(); void FinishOperations(int result);
        void PreRenameItem(uint f, IntPtr i, IntPtr n);
        void PostRenameItem(uint f, IntPtr i, IntPtr n, int r, IntPtr o);
        void PreMoveItem(uint f, IntPtr i, IntPtr d, IntPtr n);
        void PostMoveItem(uint f, IntPtr i, IntPtr d, IntPtr n, int r, IntPtr o);
        void PreCopyItem(uint f, IntPtr i, IntPtr d, IntPtr n);
        void PostCopyItem(uint f, IntPtr i, IntPtr d, IntPtr n, int r, IntPtr o);
        [PreserveSig] int PreDeleteItem(uint flags, IntPtr item);
        void PostDeleteItem(uint flags, IntPtr item, int result, IntPtr recycledItem);
        void PreNewItem(uint f, IntPtr d, IntPtr n);
        void PostNewItem(uint f, IntPtr d, IntPtr n, IntPtr t, uint a, int r, IntPtr o);
        void UpdateProgress(uint total, uint done);
        void ResetTimer(); void PauseTimer(); void ResumeTimer();
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class RecycleSink : IRecycleSink
    {
        internal bool Success;
        public int PreDeleteItem(uint flags, IntPtr item)
        {
            // Reject a shell retry that would bypass the Recycle Bin.
            const uint recycle = 0x80;
            return (flags & recycle) == 0 ? unchecked((int)0x80004004) : 0;
        }
        public void PostDeleteItem(uint flags, IntPtr item, int result, IntPtr recycledItem)
        {
            Success = result >= 0 && recycledItem != IntPtr.Zero;
        }
        public void StartOperations() {} public void FinishOperations(int result) {}
        public void PreRenameItem(uint f, IntPtr i, IntPtr n) {}
        public void PostRenameItem(uint f, IntPtr i, IntPtr n, int r, IntPtr o) {}
        public void PreMoveItem(uint f, IntPtr i, IntPtr d, IntPtr n) {}
        public void PostMoveItem(uint f, IntPtr i, IntPtr d, IntPtr n, int r, IntPtr o) {}
        public void PreCopyItem(uint f, IntPtr i, IntPtr d, IntPtr n) {}
        public void PostCopyItem(uint f, IntPtr i, IntPtr d, IntPtr n, int r, IntPtr o) {}
        public void PreNewItem(uint f, IntPtr d, IntPtr n) {}
        public void PostNewItem(uint f, IntPtr d, IntPtr n, IntPtr t, uint a, int r, IntPtr o) {}
        public void UpdateProgress(uint total, uint done) {}
        public void ResetTimer() {} public void PauseTimer() {} public void ResumeTimer() {}
    }
}
