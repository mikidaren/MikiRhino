using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;
using MikiRhino.McpServer.Localization;

namespace MikiRhino.McpServer;

// MoveFileEx (used by File.Move) cannot replace a destination held open by a reader,
// even when that reader shares deletion: dotnet/runtime#114230. Rename the staged
// file itself so its protected DACL survives; ReplaceFile would retain the old DACL.
[SupportedOSPlatform("windows")]
internal static class McpBridgeWindowsPublication
{
    internal static bool IsOpenFileConflict(Exception error) =>
        error is IOException or UnauthorizedAccessException &&
        error.HResult is unchecked((int)0x80070005) or unchecked((int)0x80070020);

    internal static void Replace(string source, string destination)
    {
        const uint deleteAndReadAttributes = 0x00010000 | 0x00000080;
        const uint shareReadWriteDelete = 7;
        const uint openExisting = 3;
        const uint openReparsePoint = 0x00200000;
        using var file = CreateFileW(source, deleteAndReadAttributes, shareReadWriteDelete,
            IntPtr.Zero, openExisting, openReparsePoint, IntPtr.Zero);
        if (file.IsInvalid) throw NativeFailure("windows.open", Marshal.GetLastPInvokeError());
        if ((File.GetAttributes(file) & (FileAttributes.ReparsePoint | FileAttributes.Directory | FileAttributes.Device)) != 0)
            throw McpI18n.Error("mcp.discoveryInvalid");

        // FILE_RENAME_INFO: Flags@0, RootDirectory@pointerSize,
        // FileNameLength@2*pointerSize, UTF-16 FileName@2*pointerSize+4.
        // This is 0/8/16/20 on x64 and 0/4/8/12 on x86. Root/padding stay zero.
        var name = Encoding.Unicode.GetBytes(destination);
        var lengthOffset = 2 * IntPtr.Size;
        var nameOffset = lengthOffset + sizeof(uint);
        var information = new byte[checked(nameOffset + name.Length + sizeof(char))];
        const uint replaceIfExistsAndPosixSemantics = 0x00000001 | 0x00000002;
        BinaryPrimitives.WriteUInt32LittleEndian(information, replaceIfExistsAndPosixSemantics);
        BinaryPrimitives.WriteUInt32LittleEndian(information.AsSpan(lengthOffset), checked((uint)name.Length));
        name.CopyTo(information, nameOffset);
        const uint fileRenameInfoEx = 22;
        if (!SetFileInformationByHandle(file, fileRenameInfoEx, information, checked((uint)information.Length)))
            throw NativeFailure("windows.rename", Marshal.GetLastPInvokeError());
        // Unsupported filesystems/Windows versions and permission failures fail closed.
        // Never delete the old descriptor, copy over it, or ignore read-only attributes.
    }

    private static IOException NativeFailure(string stage, int code)
    {
        var error = new IOException(McpI18n.Text("mcp.discoveryInvalid"), unchecked((int)(0x80070000u | (uint)code)));
        error.Data["discoveryStage"] = stage;
        return error;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string fileName, uint desiredAccess, uint shareMode,
        IntPtr securityAttributes, uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, uint informationClass,
        [In] byte[] information, uint bufferSize);
}
