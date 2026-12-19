using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Native = IntoChat.OS.Host.Execution.WindowsConfinementNative;

namespace IntoChat.OS.Host.Execution;

[SupportedOSPlatform("windows")]
internal sealed class WindowsAppContainerProcessPipes : IDisposable
{
    public IntPtr OutRead;
    public IntPtr OutWrite;
    public IntPtr ErrRead;
    public IntPtr ErrWrite;
    public IntPtr InRead;
    public IntPtr InWrite;

    public static WindowsAppContainerProcessPipes Create()
    {
        var pipes = new WindowsAppContainerProcessPipes();
        var sa = new Native.SECURITY_ATTRIBUTES
        {
            nLength = Marshal.SizeOf<Native.SECURITY_ATTRIBUTES>(),
            bInheritHandle = 1,
        };

        try
        {
            CreateInheritableChildPipe(ref sa, childReads: false, out pipes.OutRead, out pipes.OutWrite);
            CreateInheritableChildPipe(ref sa, childReads: false, out pipes.ErrRead, out pipes.ErrWrite);
            CreateInheritableChildPipe(ref sa, childReads: true, out pipes.InRead, out pipes.InWrite);
            return pipes;
        }
        catch
        {
            pipes.Dispose();
            throw;
        }
    }

    public (StreamWriter Stdin, StreamReader Stdout, StreamReader Stderr) DetachParentStreamsAndCloseChildEnds(IntPtr threadHandle)
    {
        CloseIfSet(ref InRead);
        CloseIfSet(ref OutWrite);
        CloseIfSet(ref ErrWrite);
        _ = Native.CloseHandle(threadHandle);

        var stdinWriter = new StreamWriter(
            new FileStream(new SafeFileHandle(Take(ref InWrite), ownsHandle: true), FileAccess.Write),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
        {
            AutoFlush = false,
        };
        var stdoutReader = new StreamReader(
            new FileStream(new SafeFileHandle(Take(ref OutRead), ownsHandle: true), FileAccess.Read),
            Encoding.UTF8);
        var stderrReader = new StreamReader(
            new FileStream(new SafeFileHandle(Take(ref ErrRead), ownsHandle: true), FileAccess.Read),
            Encoding.UTF8);

        return (stdinWriter, stdoutReader, stderrReader);
    }

    public void Dispose()
    {
        CloseIfSet(ref InRead);
        CloseIfSet(ref InWrite);
        CloseIfSet(ref OutRead);
        CloseIfSet(ref OutWrite);
        CloseIfSet(ref ErrRead);
        CloseIfSet(ref ErrWrite);
    }

    private static void CreateInheritableChildPipe(
        ref Native.SECURITY_ATTRIBUTES sa,
        bool childReads,
        out IntPtr readHandle,
        out IntPtr writeHandle)
    {
        Native.CheckWin32(Native.CreatePipe(out readHandle, out writeHandle, ref sa, 0), "CreatePipe");
        var parentOnlyHandle = childReads ? writeHandle : readHandle;
        Native.CheckWin32(Native.SetHandleInformation(parentOnlyHandle, Native.HANDLE_FLAG_INHERIT, 0), "SetHandleInformation");
    }

    private static void CloseIfSet(ref IntPtr handle)
    {
        if (handle != IntPtr.Zero)
        {
            _ = Native.CloseHandle(handle);
            handle = IntPtr.Zero;
        }
    }

    private static IntPtr Take(ref IntPtr handle)
    {
        var value = handle;
        handle = IntPtr.Zero;
        return value;
    }
}
