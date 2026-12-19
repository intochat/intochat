import 'dart:ffi';
import 'dart:io';

// Win32 INPUT struct layout on 64-bit Windows (40 bytes total):
//   DWORD type (4 bytes) + 4 bytes padding
//   union (32 bytes):
//     MOUSEINPUT: dx(4), dy(4), mouseData(4), dwFlags(4), time(4), pad(4), dwExtraInfo(8)
//     KEYBDINPUT: wVk(2), wScan(2), dwFlags(4), time(4), pad(4), dwExtraInfo(8)

final class _MouseInput extends Struct {
  @Int32()
  external int dx;
  @Int32()
  external int dy;
  @Uint32()
  external int mouseData;
  @Uint32()
  external int dwFlags;
  @Uint32()
  external int time;
  @IntPtr()
  external int dwExtraInfo;
}

final class _KeybdInput extends Struct {
  @Uint16()
  external int wVk;
  @Uint16()
  external int wScan;
  @Uint32()
  external int dwFlags;
  @Uint32()
  external int time;
  @IntPtr()
  external int dwExtraInfo;
}

final class _InputUnion extends Union {
  external _MouseInput mi;
  external _KeybdInput ki;
}

final class _Win32Input extends Struct {
  @Uint32()
  external int type;
  external _InputUnion u;
}

typedef _SendInputNative = Uint32 Function(
  Uint32 cInputs,
  Pointer<_Win32Input> pInputs,
  Int32 cbSize,
);
typedef _SendInputDart = int Function(
  int cInputs,
  Pointer<_Win32Input> pInputs,
  int cbSize,
);

/// Pure Win32 `SendInput` injector over `dart:ffi` — zero external binaries,
/// zero drivers, zero tunnels, zero firewall prompts.
abstract final class RemoteControlInjector {
  static const int _inputMouse = 0;
  static const int _inputKeyboard = 1;

  static const int _mouseEventfMove = 0x0001;
  static const int _mouseEventfLeftDown = 0x0002;
  static const int _mouseEventfLeftUp = 0x0004;
  static const int _mouseEventfRightDown = 0x0008;
  static const int _mouseEventfRightUp = 0x0010;
  static const int _mouseEventfMiddleDown = 0x0020;
  static const int _mouseEventfMiddleUp = 0x0040;
  static const int _mouseEventfWheel = 0x0800;
  static const int _mouseEventfHWheel = 0x01000;
  static const int _mouseEventfAbsolute = 0x8000;
  static const int _mouseEventfVirtualDesk = 0x4000;

  static const int _keyEventfKeyUp = 0x0002;

  static _SendInputDart? _sendInputFn;
  static Pointer<_Win32Input>? _inputBuf;
  static bool _initialized = false;

  static bool get isSupported => Platform.isWindows;

  static bool _ensureInit() {
    if (!Platform.isWindows) return false;
    if (_initialized) return _sendInputFn != null;
    _initialized = true;
    try {
      final user32 = DynamicLibrary.open('user32.dll');
      _sendInputFn = user32.lookupFunction<_SendInputNative, _SendInputDart>(
        'SendInput',
      );
      // Allocate a single reusable INPUT struct via VirtualAlloc/calloc-free native buffer
      // using kernel32 HeapAlloc on the process heap so we need no extra package:ffi dep.
      final kernel32 = DynamicLibrary.open('kernel32.dll');
      final getProcessHeap = kernel32
          .lookupFunction<Pointer<Void> Function(), Pointer<Void> Function()>(
            'GetProcessHeap',
          );
      final heapAlloc = kernel32
          .lookupFunction<
            Pointer<Void> Function(Pointer<Void>, Uint32, IntPtr),
            Pointer<Void> Function(Pointer<Void>, int, int)
          >('HeapAlloc');
      final heap = getProcessHeap();
      final mem = heapAlloc(
        heap,
        0x00000008 /* HEAP_ZERO_MEMORY */,
        sizeOf<_Win32Input>(),
      );
      if (mem == nullptr) {
        _sendInputFn = null;
        return false;
      }
      _inputBuf = mem.cast<_Win32Input>();
      return true;
    } catch (_) {
      _sendInputFn = null;
      return false;
    }
  }

  static void _zeroBuf() {
    final buf = _inputBuf!;
    buf.ref.type = 0;
    buf.ref.u.mi.dx = 0;
    buf.ref.u.mi.dy = 0;
    buf.ref.u.mi.mouseData = 0;
    buf.ref.u.mi.dwFlags = 0;
    buf.ref.u.mi.time = 0;
    buf.ref.u.mi.dwExtraInfo = 0;
  }

  static void moveMouseNormalized(double nx, double ny) {
    if (!_ensureInit()) return;
    _zeroBuf();
    final clampedX = nx.clamp(0.0, 1.0);
    final clampedY = ny.clamp(0.0, 1.0);
    final buf = _inputBuf!;
    buf.ref.type = _inputMouse;
    buf.ref.u.mi.dx = (clampedX * 65535.0).round();
    buf.ref.u.mi.dy = (clampedY * 65535.0).round();
    buf.ref.u.mi.dwFlags =
        _mouseEventfMove | _mouseEventfAbsolute | _mouseEventfVirtualDesk;
    _sendInputFn!(1, buf, sizeOf<_Win32Input>());
  }

  static void mouseButton({required String button, required bool down}) {
    if (!_ensureInit()) return;
    final flag = switch ((button, down)) {
      ('left', true) => _mouseEventfLeftDown,
      ('left', false) => _mouseEventfLeftUp,
      ('right', true) => _mouseEventfRightDown,
      ('right', false) => _mouseEventfRightUp,
      ('middle', true) => _mouseEventfMiddleDown,
      ('middle', false) => _mouseEventfMiddleUp,
      _ => 0,
    };
    if (flag == 0) return;
    _zeroBuf();
    final buf = _inputBuf!;
    buf.ref.type = _inputMouse;
    buf.ref.u.mi.dwFlags = flag;
    _sendInputFn!(1, buf, sizeOf<_Win32Input>());
  }

  static void mouseWheel({required double dx, required double dy}) {
    if (!_ensureInit()) return;
    if (dy.abs() > 0.01) {
      _zeroBuf();
      final buf = _inputBuf!;
      buf.ref.type = _inputMouse;
      buf.ref.u.mi.dwFlags = _mouseEventfWheel;
      // Flutter scroll deltaY > 0 means scroll down; Win32 WHEEL_DELTA is negative for down.
      buf.ref.u.mi.mouseData = (-dy * 120.0).round() & 0xFFFFFFFF;
      _sendInputFn!(1, buf, sizeOf<_Win32Input>());
    }
    if (dx.abs() > 0.01) {
      _zeroBuf();
      final buf = _inputBuf!;
      buf.ref.type = _inputMouse;
      buf.ref.u.mi.dwFlags = _mouseEventfHWheel;
      buf.ref.u.mi.mouseData = (dx * 120.0).round() & 0xFFFFFFFF;
      _sendInputFn!(1, buf, sizeOf<_Win32Input>());
    }
  }

  static void keyEvent({required int virtualKey, required bool down}) {
    if (!_ensureInit()) return;
    if (virtualKey <= 0 || virtualKey > 0xFE) return;
    _zeroBuf();
    final buf = _inputBuf!;
    buf.ref.type = _inputKeyboard;
    buf.ref.u.ki.wVk = virtualKey;
    buf.ref.u.ki.dwFlags = down ? 0 : _keyEventfKeyUp;
    _sendInputFn!(1, buf, sizeOf<_Win32Input>());
  }
}
