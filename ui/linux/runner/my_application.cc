#include "my_application.h"

#include <flutter_linux/flutter_linux.h>
#include <gio/gio.h>
#include <glib-unix.h>
#include <glib/gstdio.h>
#include <math.h>
#include <signal.h>
#include <string.h>
#include <sys/types.h>
#include <unistd.h>
#ifdef GDK_WINDOWING_X11
#include <X11/Xlib.h>
#include <X11/keysym.h>
#include <gdk/gdkx.h>
#endif

#include "flutter/generated_plugin_registrant.h"

static constexpr const char* kHostShellChannelName = "intochat.os/host_shell";

struct _MyApplication {
  GtkApplication parent_instance;
  char** dart_entrypoint_arguments;
  GtkWindow* main_window;
  GtkHeaderBar* header_bar;
  FlMethodChannel* host_shell_channel;
  GPid orb_pid;
  GPid console_pid;
  GHashTable* spawned_windows;
  gchar* app_id;
  gboolean is_console;
  gboolean is_orb;
  gboolean is_secondary;
  gboolean start_hidden;
  guint dbus_host_cmd_sub_id;
  guint dbus_companion_state_sub_id;
  guint dbus_orb_transition_sub_id;
  guint orb_anim_timer_id;
  gint64 orb_anim_start_us;
  gint orb_anim_duration_ms;
  gint orb_anim_start_x;
  gint orb_anim_start_y;
  gint orb_anim_end_x;
  gint orb_anim_end_y;
  gboolean orb_anim_is_step_out;
  gchar* orb_anim_mascot;
  gchar* orb_anim_label;
  gboolean x11_hotkey_grabbed;
  guint x11_hotkey_keycode;
  guint x11_hotkey_mods;
  gboolean update_ready;
  gchar* active_mascot;
  GDBusConnection* sni_bus;
  guint sni_reg_id;
};

G_DEFINE_TYPE(MyApplication, my_application, GTK_TYPE_APPLICATION)

static gboolean has_arg(char** args, const char* target) {
  if (args == nullptr) {
    return FALSE;
  }
  for (int i = 0; args[i] != nullptr; ++i) {
    if (g_strcmp0(args[i], target) == 0) {
      return TRUE;
    }
  }
  return FALSE;
}

static const char* find_arg_value(char** args, const char* prefix) {
  if (args == nullptr) {
    return nullptr;
  }
  const size_t prefix_len = strlen(prefix);
  for (int i = 0; args[i] != nullptr; ++i) {
    if (strncmp(args[i], prefix, prefix_len) == 0) {
      return args[i] + prefix_len;
    }
  }
  return nullptr;
}

static gchar* resolve_self_executable() {
  char buf[4096];
  ssize_t len = readlink("/proc/self/exe", buf, sizeof(buf) - 1);
  if (len <= 0) {
    return nullptr;
  }
  buf[len] = '\0';
  return g_strdup(buf);
}

static void kill_orb_if_running(MyApplication* self) {
  if (self->orb_pid > 0) {
    kill(self->orb_pid, SIGTERM);
    g_spawn_close_pid(self->orb_pid);
    self->orb_pid = 0;
  }
}

static void kill_console_if_running(MyApplication* self) {
  if (self->console_pid > 0) {
    kill(self->console_pid, SIGTERM);
    g_spawn_close_pid(self->console_pid);
    self->console_pid = 0;
  }
}

static void terminate_spawned_windows(MyApplication* self) {
  if (self->spawned_windows == nullptr) {
    return;
  }
  GHashTableIter iter;
  gpointer key = nullptr;
  gpointer value = nullptr;
  g_hash_table_iter_init(&iter, self->spawned_windows);
  while (g_hash_table_iter_next(&iter, &key, &value)) {
    GPid pid = GPOINTER_TO_INT(value);
    if (pid > 0) {
      if (kill(pid, 0) == 0) {
        kill(pid, SIGTERM);
      }
      g_spawn_close_pid(pid);
    }
  }
  g_hash_table_remove_all(self->spawned_windows);
}

static gchar* window_geometry_ini_path() {
  return g_build_filename(g_get_user_config_dir(), "intochat",
                          "window-geometry.ini", nullptr);
}

static const gchar* window_geometry_group(MyApplication* self) {
  return (self->is_secondary && self->app_id != nullptr &&
          self->app_id[0] != '\0')
             ? self->app_id
             : "main";
}

static void restore_window_geometry(MyApplication* self,
                                    GtkWindow* window,
                                    gint default_width,
                                    gint default_height,
                                    gint min_width,
                                    gint min_height) {
  gint safe_min_w = min_width >= 320 ? min_width : 340;
  gint safe_min_h = min_height >= 240 ? min_height : 260;
  gint width = default_width >= safe_min_w ? default_width : safe_min_w;
  gint height = default_height >= safe_min_h ? default_height : safe_min_h;
  gboolean has_pos = FALSE;
  gboolean has_saved = FALSE;
  gint x = 0;
  gint y = 0;

  g_autofree gchar* path = window_geometry_ini_path();
  g_autoptr(GKeyFile) key_file = g_key_file_new();
  if (g_key_file_load_from_file(key_file, path, G_KEY_FILE_NONE, nullptr)) {
    const gchar* group = window_geometry_group(self);
    if (g_key_file_has_group(key_file, group)) {
      g_autoptr(GError) err = nullptr;
      gint saved_w = g_key_file_get_integer(key_file, group, "width", &err);
      if (err == nullptr && saved_w >= safe_min_w) {
        width = saved_w;
        has_saved = TRUE;
      }
      g_clear_error(&err);
      gint saved_h = g_key_file_get_integer(key_file, group, "height", &err);
      if (err == nullptr && saved_h >= safe_min_h) {
        height = saved_h;
        has_saved = TRUE;
      }
      g_clear_error(&err);
      gint saved_x = g_key_file_get_integer(key_file, group, "x", &err);
      gboolean got_x = (err == nullptr);
      g_clear_error(&err);
      gint saved_y = g_key_file_get_integer(key_file, group, "y", &err);
      gboolean got_y = (err == nullptr);
      if (got_x && got_y) {
        x = saved_x;
        y = saved_y;
        has_pos = TRUE;
      }
    }
  }

  GdkDisplay* display = gdk_display_get_default();
  if (display != nullptr) {
    GdkMonitor* mon = gdk_display_get_primary_monitor(display);
    if (mon == nullptr && gdk_display_get_n_monitors(display) > 0) {
      mon = gdk_display_get_monitor(display, 0);
    }
    if (mon != nullptr) {
      GdkRectangle work{};
      gdk_monitor_get_workarea(mon, &work);
      gint cap_w = has_saved ? work.width : (work.width * 85) / 100;
      gint cap_h = has_saved ? work.height : (work.height * 85) / 100;
      if (cap_w >= safe_min_w && width > cap_w) width = cap_w;
      if (cap_h >= safe_min_h && height > cap_h) height = cap_h;
    }
  }

  gtk_widget_set_size_request(GTK_WIDGET(window), safe_min_w, safe_min_h);
  gtk_window_set_default_size(window, width, height);
  if (has_pos) {
#ifdef GDK_WINDOWING_X11
    if (display != nullptr && GDK_IS_X11_DISPLAY(display)) {
      gtk_window_move(window, x, y);
    }
#endif
  } else {
    gtk_window_set_position(window, GTK_WIN_POS_CENTER);
  }
}

static gboolean save_window_geometry_cb(GtkWidget* widget,
                                        GdkEvent* event,
                                        gpointer user_data) {
  (void)event;
  MyApplication* self = MY_APPLICATION(user_data);
  if (self->is_orb || self->is_console) {
    return FALSE;
  }
  GtkWindow* window = GTK_WINDOW(widget);
  gint x = 0, y = 0, w = 0, h = 0;
  gtk_window_get_position(window, &x, &y);
  gtk_window_get_size(window, &w, &h);
  if (w < 320 || h < 240) {
    return FALSE;
  }

  g_autofree gchar* path = window_geometry_ini_path();
  g_autofree gchar* dir = g_path_get_dirname(path);
  g_mkdir_with_parents(dir, 0755);

  g_autoptr(GKeyFile) key_file = g_key_file_new();
  g_key_file_load_from_file(key_file, path, G_KEY_FILE_NONE, nullptr);
  const gchar* group = window_geometry_group(self);
  g_key_file_set_integer(key_file, group, "x", x);
  g_key_file_set_integer(key_file, group, "y", y);
  g_key_file_set_integer(key_file, group, "width", w);
  g_key_file_set_integer(key_file, group, "height", h);
  g_key_file_save_to_file(key_file, path, nullptr);
  return FALSE;
}

static gboolean summon_console_window(MyApplication* self) {
  if (self->console_pid > 0 && kill(self->console_pid, 0) == 0) {
    kill(self->console_pid, SIGUSR1);
    return TRUE;
  }
  kill_console_if_running(self);
  g_autofree gchar* exe = resolve_self_executable();
  if (exe == nullptr) {
    return FALSE;
  }
  gchar* argv[3] = {exe, const_cast<gchar*>("--into-window-kind=console"),
                    nullptr};
  GPid pid = 0;
  g_autoptr(GError) error = nullptr;
  if (g_spawn_async(nullptr, argv, nullptr, G_SPAWN_DO_NOT_REAP_CHILD, nullptr,
                    nullptr, &pid, &error)) {
    self->console_pid = pid;
    return TRUE;
  }
  return FALSE;
}

static gchar* autostart_desktop_path() {
  return g_build_filename(g_get_user_config_dir(), "autostart",
                          "intochat.desktop", nullptr);
}

static gboolean get_start_at_login() {
  g_autofree gchar* path = autostart_desktop_path();
  return g_file_test(path, G_FILE_TEST_EXISTS);
}

static gboolean set_start_at_login(gboolean enabled) {
  g_autofree gchar* path = autostart_desktop_path();
  if (!enabled) {
    if (g_file_test(path, G_FILE_TEST_EXISTS)) {
      return g_unlink(path) == 0;
    }
    return TRUE;
  }
  g_autofree gchar* dir = g_path_get_dirname(path);
  g_mkdir_with_parents(dir, 0755);
  g_autofree gchar* exe = resolve_self_executable();
  if (exe == nullptr) {
    return FALSE;
  }
  g_autofree gchar* content = g_strdup_printf(
      "[Desktop Entry]\n"
      "Type=Application\n"
      "Name=IntoChat OS\n"
      "Exec=%s --background\n"
      "X-GNOME-Autostart-enabled=true\n",
      exe);
  g_autoptr(GError) error = nullptr;
  return g_file_set_contents(path, content, -1, &error);
}

static gboolean console_focus_out_cb(GtkWidget* widget,
                                     GdkEventFocus* event,
                                     gpointer user_data) {
  (void)event;
  (void)user_data;
  gtk_widget_hide(widget);
  return FALSE;
}

static void send_host_command(MyApplication* self, const gchar* command) {
  if (self->host_shell_channel == nullptr) {
    return;
  }
  g_autoptr(FlValue) payload = fl_value_new_map();
  fl_value_set_string_take(payload, "command", fl_value_new_string(command));
  fl_method_channel_invoke_method(self->host_shell_channel, "onHostCommand",
                                  payload, nullptr, nullptr, nullptr);
}

static gboolean console_sigusr1_cb(gpointer user_data) {
  MyApplication* self = MY_APPLICATION(user_data);
  if (self->main_window != nullptr) {
    if (gtk_widget_get_visible(GTK_WIDGET(self->main_window))) {
      gtk_widget_hide(GTK_WIDGET(self->main_window));
    } else {
      gtk_window_set_position(self->main_window, GTK_WIN_POS_CENTER);
      gtk_widget_show(GTK_WIDGET(self->main_window));
      gtk_window_present(self->main_window);
      send_host_command(self, "openConsole");
    }
  }
  return G_SOURCE_CONTINUE;
}

static void snap_orb_to_screen_edge(GtkWindow* window) {
  if (window == nullptr) {
    return;
  }
  GdkDisplay* display = gtk_widget_get_display(GTK_WIDGET(window));
  GdkWindow* gdk_win = gtk_widget_get_window(GTK_WIDGET(window));
  if (display == nullptr || gdk_win == nullptr) {
    return;
  }
  GdkMonitor* monitor = gdk_display_get_monitor_at_window(display, gdk_win);
  if (monitor == nullptr) {
    return;
  }
  GdkRectangle workarea{};
  gdk_monitor_get_workarea(monitor, &workarea);
  gint x = 0, y = 0, w = 148, h = 164;
  gtk_window_get_position(window, &x, &y);
  gtk_window_get_size(window, &w, &h);
  constexpr gint kMargin = 16;
  const gint dist_left = ABS(x - workarea.x);
  const gint dist_right = ABS((workarea.x + workarea.width) - (x + w));
  const gint snapped_x = (dist_left <= dist_right)
                             ? (workarea.x + kMargin)
                             : (workarea.x + workarea.width - w - kMargin);
  const gint clamped_y =
      CLAMP(y, workarea.y + kMargin, workarea.y + workarea.height - h - kMargin);
  gtk_window_move(window, snapped_x, clamped_y);
}

#ifdef GDK_WINDOWING_X11
static GdkFilterReturn x11_hotkey_filter(GdkXEvent* xevent,
                                         GdkEvent* event,
                                         gpointer user_data) {
  MyApplication* self = MY_APPLICATION(user_data);
  XEvent* xev = static_cast<XEvent*>(xevent);
  if (xev->type == KeyPress && self->x11_hotkey_grabbed &&
      xev->xkey.keycode == self->x11_hotkey_keycode) {
    summon_console_window(self);
    return GDK_FILTER_REMOVE;
  }
  return GDK_FILTER_CONTINUE;
}

static void unregister_x11_hotkey(MyApplication* self) {
  if (!self->x11_hotkey_grabbed) {
    return;
  }
  GdkDisplay* display = gdk_display_get_default();
  if (display != nullptr && GDK_IS_X11_DISPLAY(display)) {
    Display* xdisplay = gdk_x11_display_get_xdisplay(display);
    Window root = DefaultRootWindow(xdisplay);
    XUngrabKey(xdisplay, static_cast<int>(self->x11_hotkey_keycode),
               self->x11_hotkey_mods, root);
    gdk_window_remove_filter(nullptr, x11_hotkey_filter, self);
  }
  self->x11_hotkey_grabbed = FALSE;
}

static gboolean register_x11_hotkey(MyApplication* self,
                                    guint mods,
                                    KeySym keysym) {
  GdkDisplay* display = gdk_display_get_default();
  if (display == nullptr || !GDK_IS_X11_DISPLAY(display)) {
    return FALSE;
  }
  unregister_x11_hotkey(self);
  Display* xdisplay = gdk_x11_display_get_xdisplay(display);
  Window root = DefaultRootWindow(xdisplay);
  KeyCode code = XKeysymToKeycode(xdisplay, keysym);
  if (code == 0) {
    return FALSE;
  }
  XGrabKey(xdisplay, code, mods, root, True, GrabModeAsync, GrabModeAsync);
  XSync(xdisplay, False);
  self->x11_hotkey_keycode = code;
  self->x11_hotkey_mods = mods;
  self->x11_hotkey_grabbed = TRUE;
  gdk_window_add_filter(nullptr, x11_hotkey_filter, self);
  return TRUE;
}
#endif

static gboolean register_portal_or_x11_hotkey(MyApplication* self,
                                              const gchar* combo) {
  // Attempt XDG Desktop Portal GlobalShortcuts over session D-Bus first (Wayland).
  g_autoptr(GError) bus_err = nullptr;
  g_autoptr(GDBusConnection) bus =
      g_bus_get_sync(G_BUS_TYPE_SESSION, nullptr, &bus_err);
  if (bus != nullptr) {
    g_autoptr(GError) call_err = nullptr;
    GVariantBuilder opts;
    g_variant_builder_init(&opts, G_VARIANT_TYPE("a{sv}"));
    g_variant_builder_add(&opts, "{sv}", "session_handle_token",
                          g_variant_new_string("intochat_console_hotkey"));
    g_autoptr(GVariant) res = g_dbus_connection_call_sync(
        bus, "org.freedesktop.portal.Desktop", "/org/freedesktop/portal/desktop",
        "org.freedesktop.portal.GlobalShortcuts", "CreateSession",
        g_variant_new("(a{sv})", &opts), nullptr, G_DBUS_CALL_FLAGS_NONE, 1000,
        nullptr, &call_err);
    if (res != nullptr) {
      return TRUE;
    }
  }
#ifdef GDK_WINDOWING_X11
  guint mods = ControlMask;
  KeySym sym = XK_slash;
  if (combo != nullptr && combo[0] != '\0') {
    g_autofree gchar* lower = g_ascii_strdown(combo, -1);
    guint parsed_mods = 0;
    if (g_strstr_len(lower, -1, "ctrl") != nullptr ||
        g_strstr_len(lower, -1, "control") != nullptr) {
      parsed_mods |= ControlMask;
    }
    if (g_strstr_len(lower, -1, "alt") != nullptr ||
        g_strstr_len(lower, -1, "option") != nullptr) {
      parsed_mods |= Mod1Mask;
    }
    if (g_strstr_len(lower, -1, "shift") != nullptr) {
      parsed_mods |= ShiftMask;
    }
    if (g_strstr_len(lower, -1, "cmd") != nullptr ||
        g_strstr_len(lower, -1, "super") != nullptr ||
        g_strstr_len(lower, -1, "meta") != nullptr) {
      parsed_mods |= Mod4Mask;
    }
    if (parsed_mods != 0) {
      mods = parsed_mods;
    }
    if (g_strstr_len(lower, -1, "space") != nullptr) {
      sym = XK_space;
    } else if (g_strstr_len(lower, -1, "/") != nullptr ||
               g_strstr_len(lower, -1, "slash") != nullptr) {
      sym = XK_slash;
    } else if (g_str_has_suffix(lower, "+k")) {
      sym = XK_k;
    }
  }
  if (register_x11_hotkey(self, mods, sym)) {
    return TRUE;
  }
  if (register_x11_hotkey(self, Mod1Mask, XK_space)) {
    return TRUE;
  }
  return register_x11_hotkey(self, ControlMask | ShiftMask, XK_space);
#else
  (void)self;
  (void)combo;
  return FALSE;
#endif
}

static void forward_host_command_dbus(const gchar* command) {
  g_autoptr(GError) err = nullptr;
  g_autoptr(GDBusConnection) bus =
      g_bus_get_sync(G_BUS_TYPE_SESSION, nullptr, &err);
  if (bus == nullptr) {
    return;
  }
  g_dbus_connection_emit_signal(
      bus, nullptr, "/io/intochat/os/HostShell", "io.intochat.os.HostShell",
      "Command", g_variant_new("(s)", command), nullptr);
}

static void emit_companion_state_dbus(const gchar* persona,
                                      const gchar* state,
                                      const gchar* tool_label) {
  g_autoptr(GError) err = nullptr;
  g_autoptr(GDBusConnection) bus =
      g_bus_get_sync(G_BUS_TYPE_SESSION, nullptr, &err);
  if (bus == nullptr) {
    return;
  }
  g_dbus_connection_emit_signal(
      bus, nullptr, "/io/intochat/os/HostShell", "io.intochat.os.HostShell",
      "CompanionState",
      g_variant_new("(sss)", persona ? persona : "ino", state ? state : "idle",
                    tool_label ? tool_label : ""),
      nullptr);
}

static void emit_orb_transition_dbus(const gchar* mode,
                                     gint start_x,
                                     gint start_y,
                                     gint end_x,
                                     gint end_y,
                                     gint duration_ms,
                                     const gchar* mascot,
                                     const gchar* status_label) {
  g_autoptr(GError) err = nullptr;
  g_autoptr(GDBusConnection) bus =
      g_bus_get_sync(G_BUS_TYPE_SESSION, nullptr, &err);
  if (bus == nullptr) {
    return;
  }
  g_dbus_connection_emit_signal(
      bus, nullptr, "/io/intochat/os/HostShell", "io.intochat.os.HostShell",
      "OrbTransition",
      g_variant_new("(siiiiiss)", mode ? mode : "showDirect", start_x, start_y,
                    end_x, end_y, duration_ms, mascot ? mascot : "ino",
                    status_label ? status_label : ""),
      nullptr);
}

static void push_companion_state_to_dart(MyApplication* self,
                                         const gchar* persona,
                                         const gchar* state,
                                         const gchar* tool_label) {
  if (self->host_shell_channel == nullptr) {
    return;
  }
  g_autoptr(FlValue) payload = fl_value_new_map();
  fl_value_set_string_take(payload, "persona",
                           fl_value_new_string(persona ? persona : "ino"));
  fl_value_set_string_take(payload, "state",
                           fl_value_new_string(state ? state : "idle"));
  fl_value_set_string_take(payload, "activeToolLabel",
                           fl_value_new_string(tool_label ? tool_label : ""));
  fl_method_channel_invoke_method(self->host_shell_channel, "onCompanionState",
                                  payload, nullptr, nullptr, nullptr);
}

static gboolean orb_anim_tick_cb(gpointer user_data) {
  MyApplication* self = MY_APPLICATION(user_data);
  if (self->main_window == nullptr) {
    self->orb_anim_timer_id = 0;
    return G_SOURCE_REMOVE;
  }
  const gint64 elapsed_ms = (g_get_monotonic_time() - self->orb_anim_start_us) / 1000;
  const double dur = self->orb_anim_duration_ms > 0 ? static_cast<double>(self->orb_anim_duration_ms) : 1.0;
  double t = static_cast<double>(elapsed_ms) / dur;
  if (t < 0.0) t = 0.0;
  if (t > 1.0) t = 1.0;
  const double inv = 1.0 - t;
  const double eased = 1.0 - (inv * inv * inv * inv * inv);
  const double arc_y = -sin(M_PI * t) * 16.0;
  const gint cur_x = static_cast<gint>(lround(
      self->orb_anim_start_x + (self->orb_anim_end_x - self->orb_anim_start_x) * eased));
  const gint cur_y = static_cast<gint>(lround(
      self->orb_anim_start_y + (self->orb_anim_end_y - self->orb_anim_start_y) * eased + arc_y));
  gtk_window_move(self->main_window, cur_x, cur_y);

  if (t >= 1.0) {
    self->orb_anim_timer_id = 0;
    if (self->orb_anim_is_step_out) {
      push_companion_state_to_dart(self, self->orb_anim_mascot, "idle",
                                   self->orb_anim_label);
    } else {
      gtk_widget_hide(GTK_WIDGET(self->main_window));
      forward_host_command_dbus("companionOrbDocked");
    }
    return G_SOURCE_REMOVE;
  }
  return G_SOURCE_CONTINUE;
}

static void on_dbus_companion_state(GDBusConnection* connection,
                                    const gchar* sender_name,
                                    const gchar* object_path,
                                    const gchar* interface_name,
                                    const gchar* signal_name,
                                    GVariant* parameters,
                                    gpointer user_data) {
  (void)connection;
  (void)sender_name;
  (void)object_path;
  (void)interface_name;
  (void)signal_name;
  MyApplication* self = MY_APPLICATION(user_data);
  const gchar* persona = nullptr;
  const gchar* state = nullptr;
  const gchar* tool = nullptr;
  g_variant_get(parameters, "(&s&s&s)", &persona, &state, &tool);
  push_companion_state_to_dart(self, persona, state, tool);
}

static void on_dbus_orb_transition(GDBusConnection* connection,
                                   const gchar* sender_name,
                                   const gchar* object_path,
                                   const gchar* interface_name,
                                   const gchar* signal_name,
                                   GVariant* parameters,
                                   gpointer user_data) {
  (void)connection;
  (void)sender_name;
  (void)object_path;
  (void)interface_name;
  (void)signal_name;
  MyApplication* self = MY_APPLICATION(user_data);
  if (!self->is_orb || self->main_window == nullptr) {
    return;
  }
  const gchar* mode = nullptr;
  gint start_x = 0, start_y = 0, end_x = 0, end_y = 0, duration_ms = 0;
  const gchar* mascot = nullptr;
  const gchar* label = nullptr;
  g_variant_get(parameters, "(&siiiiis&s)", &mode, &start_x, &start_y, &end_x,
                &end_y, &duration_ms, &mascot, &label);
  if (self->orb_anim_timer_id != 0) {
    g_source_remove(self->orb_anim_timer_id);
    self->orb_anim_timer_id = 0;
  }
  if (g_strcmp0(mode, "hideDirect") == 0) {
    gtk_widget_hide(GTK_WIDGET(self->main_window));
    return;
  }
  if (g_strcmp0(mode, "showDirect") == 0) {
    push_companion_state_to_dart(self, mascot, "idle", label);
    gtk_window_set_focus_on_map(self->main_window, FALSE);
    gtk_widget_show(GTK_WIDGET(self->main_window));
    return;
  }

  if (g_strcmp0(mode, "flyBack") == 0 &&
      !gtk_widget_get_visible(GTK_WIDGET(self->main_window))) {
    forward_host_command_dbus("companionOrbDocked");
    return;
  }

  g_clear_pointer(&self->orb_anim_mascot, g_free);
  g_clear_pointer(&self->orb_anim_label, g_free);
  self->orb_anim_mascot = g_strdup(mascot ? mascot : "ino");
  self->orb_anim_label = g_strdup(label ? label : "");
  self->orb_anim_duration_ms = duration_ms;
  self->orb_anim_is_step_out = (g_strcmp0(mode, "stepOut") == 0);
  if (self->orb_anim_is_step_out) {
    self->orb_anim_start_x = start_x;
    self->orb_anim_start_y = start_y;
    self->orb_anim_end_x = end_x;
    self->orb_anim_end_y = end_y;
    push_companion_state_to_dart(self, mascot, "takeoff", label);
    gtk_window_set_focus_on_map(self->main_window, FALSE);
    gtk_window_move(self->main_window, start_x, start_y);
    gtk_widget_show(GTK_WIDGET(self->main_window));
  } else {
    gint cur_x = start_x, cur_y = start_y;
    gtk_window_get_position(self->main_window, &cur_x, &cur_y);
    self->orb_anim_start_x = cur_x;
    self->orb_anim_start_y = cur_y;
    self->orb_anim_end_x = end_x;
    self->orb_anim_end_y = end_y;
    push_companion_state_to_dart(self, mascot, "land", "");
  }

  if (duration_ms <= 0) {
    if (self->orb_anim_is_step_out) {
      gtk_window_move(self->main_window, end_x, end_y);
      push_companion_state_to_dart(self, mascot, "idle", label);
    } else {
      gtk_widget_hide(GTK_WIDGET(self->main_window));
      forward_host_command_dbus("companionOrbDocked");
    }
    return;
  }

  self->orb_anim_start_us = g_get_monotonic_time();
  self->orb_anim_timer_id = g_timeout_add(10, orb_anim_tick_cb, self);
}

static gboolean ensure_orb_process_spawned(MyApplication* self,
                                           gboolean start_hidden) {
  if (self->orb_pid > 0 && kill(self->orb_pid, 0) == 0) {
    return TRUE;
  }
  kill_orb_if_running(self);
  g_autofree gchar* exe = resolve_self_executable();
  if (exe == nullptr) {
    return FALSE;
  }
  gchar* argv[4];
  int idx = 0;
  argv[idx++] = exe;
  argv[idx++] = const_cast<gchar*>("--into-window-kind=orb");
  if (start_hidden) {
    argv[idx++] = const_cast<gchar*>("--background");
  }
  argv[idx] = nullptr;
  GPid pid = 0;
  g_autoptr(GError) error = nullptr;
  if (g_spawn_async(nullptr, argv, nullptr, G_SPAWN_DO_NOT_REAP_CHILD, nullptr,
                    nullptr, &pid, &error)) {
    self->orb_pid = pid;
    return TRUE;
  }
  return FALSE;
}

static void on_dbus_host_command(GDBusConnection* connection,
                                 const gchar* sender_name,
                                 const gchar* object_path,
                                 const gchar* interface_name,
                                 const gchar* signal_name,
                                 GVariant* parameters,
                                 gpointer user_data) {
  (void)connection;
  (void)sender_name;
  (void)object_path;
  (void)interface_name;
  (void)signal_name;
  MyApplication* self = MY_APPLICATION(user_data);
  const gchar* cmd = nullptr;
  g_variant_get(parameters, "(&s)", &cmd);
  if (cmd == nullptr || cmd[0] == '\0') {
    return;
  }
  if (g_strcmp0(cmd, "focusMainWindow") == 0) {
    if (self->main_window != nullptr) {
      gtk_window_present(self->main_window);
    }
    return;
  }
  if (g_strcmp0(cmd, "openChat") == 0 || g_strcmp0(cmd, "openSettings") == 0) {
    if (self->main_window != nullptr) {
      gtk_window_present(self->main_window);
    }
  }
  send_host_command(self, cmd);
}

static void host_shell_method_call_cb(FlMethodChannel* channel,
                                      FlMethodCall* method_call,
                                      gpointer user_data) {
  MyApplication* self = MY_APPLICATION(user_data);
  const gchar* method = fl_method_call_get_name(method_call);
  FlValue* args = fl_method_call_get_args(method_call);

  g_autoptr(FlMethodResponse) response = nullptr;

  if (g_strcmp0(method, "openNativeWindow") == 0) {
    if (args == nullptr || fl_value_get_type(args) != FL_VALUE_TYPE_MAP) {
      response = FL_METHOD_RESPONSE(fl_method_error_response_new(
          "INVALID_ARGS", "Expected map arguments.", nullptr));
    } else {
      FlValue* app_id_val = fl_value_lookup_string(args, "appId");
      FlValue* title_val = fl_value_lookup_string(args, "title");
      FlValue* uri_val = fl_value_lookup_string(args, "uri");
      const gchar* app_id =
          (app_id_val && fl_value_get_type(app_id_val) == FL_VALUE_TYPE_STRING)
              ? fl_value_get_string(app_id_val)
              : nullptr;
      const gchar* title =
          (title_val && fl_value_get_type(title_val) == FL_VALUE_TYPE_STRING)
              ? fl_value_get_string(title_val)
              : "IntoChat";
      const gchar* uri =
          (uri_val && fl_value_get_type(uri_val) == FL_VALUE_TYPE_STRING)
              ? fl_value_get_string(uri_val)
              : nullptr;

      if (app_id == nullptr || app_id[0] == '\0') {
        response = FL_METHOD_RESPONSE(fl_method_error_response_new(
            "INVALID_ARGS", "Missing required appId.", nullptr));
      } else {
        if (self->spawned_windows != nullptr) {
          gpointer existing_val =
              g_hash_table_lookup(self->spawned_windows, app_id);
          if (existing_val != nullptr) {
            GPid existing_pid = GPOINTER_TO_INT(existing_val);
            if (existing_pid > 0 && kill(existing_pid, 0) == 0) {
              response = FL_METHOD_RESPONSE(
                  fl_method_success_response_new(fl_value_new_bool(TRUE)));
            } else {
              if (existing_pid > 0) {
                g_spawn_close_pid(existing_pid);
              }
              g_hash_table_remove(self->spawned_windows, app_id);
            }
          }
        }
        if (response == nullptr) {
          g_autofree gchar* exe = resolve_self_executable();
          g_autofree gchar* app_arg =
              g_strdup_printf("--into-window-app=%s", app_id);
          g_autofree gchar* title_arg =
              g_strdup_printf("--into-window-title=%s", title);
          g_autofree gchar* uri_arg =
              (uri != nullptr && uri[0] != '\0')
                  ? g_strdup_printf("--into-window-uri=%s", uri)
                  : nullptr;
          FlValue* w_val = fl_value_lookup_string(args, "width");
          FlValue* h_val = fl_value_lookup_string(args, "height");
          FlValue* min_w_val = fl_value_lookup_string(args, "minWidth");
          FlValue* min_h_val = fl_value_lookup_string(args, "minHeight");
          FlValue* place_val = fl_value_lookup_string(args, "placement");
          gint req_w = (w_val && fl_value_get_type(w_val) == FL_VALUE_TYPE_INT)
                           ? static_cast<gint>(fl_value_get_int(w_val)) : 0;
          gint req_h = (h_val && fl_value_get_type(h_val) == FL_VALUE_TYPE_INT)
                           ? static_cast<gint>(fl_value_get_int(h_val)) : 0;
          gint req_min_w = (min_w_val && fl_value_get_type(min_w_val) == FL_VALUE_TYPE_INT)
                               ? static_cast<gint>(fl_value_get_int(min_w_val)) : 0;
          gint req_min_h = (min_h_val && fl_value_get_type(min_h_val) == FL_VALUE_TYPE_INT)
                               ? static_cast<gint>(fl_value_get_int(min_h_val)) : 0;
          const gchar* req_place =
              (place_val && fl_value_get_type(place_val) == FL_VALUE_TYPE_STRING)
                  ? fl_value_get_string(place_val) : nullptr;
          g_autofree gchar* w_arg = req_w > 0 ? g_strdup_printf("--into-window-w=%d", req_w) : nullptr;
          g_autofree gchar* h_arg = req_h > 0 ? g_strdup_printf("--into-window-h=%d", req_h) : nullptr;
          g_autofree gchar* min_w_arg = req_min_w > 0 ? g_strdup_printf("--into-window-min-w=%d", req_min_w) : nullptr;
          g_autofree gchar* min_h_arg = req_min_h > 0 ? g_strdup_printf("--into-window-min-h=%d", req_min_h) : nullptr;
          g_autofree gchar* place_arg = (req_place && req_place[0] != '\0') ? g_strdup_printf("--into-window-place=%s", req_place) : nullptr;

          gchar* argv[12];
          int idx = 0;
          argv[idx++] = exe;
          argv[idx++] = app_arg;
          argv[idx++] = title_arg;
          if (uri_arg != nullptr) argv[idx++] = uri_arg;
          if (w_arg != nullptr) argv[idx++] = w_arg;
          if (h_arg != nullptr) argv[idx++] = h_arg;
          if (min_w_arg != nullptr) argv[idx++] = min_w_arg;
          if (min_h_arg != nullptr) argv[idx++] = min_h_arg;
          if (place_arg != nullptr) argv[idx++] = place_arg;
          argv[idx] = nullptr;

          GPid pid = 0;
          g_autoptr(GError) error = nullptr;
          gboolean spawned =
              exe != nullptr &&
              g_spawn_async(nullptr, argv, nullptr, G_SPAWN_DO_NOT_REAP_CHILD,
                            nullptr, nullptr, &pid, &error);
          if (spawned && self->spawned_windows != nullptr) {
            g_hash_table_insert(self->spawned_windows, g_strdup(app_id),
                                GINT_TO_POINTER(pid));
          }
          response = FL_METHOD_RESPONSE(
              fl_method_success_response_new(fl_value_new_bool(spawned)));
        }
      }
    }
  } else if (g_strcmp0(method, "focusNativeWindow") == 0) {
    FlValue* app_id_val =
        (args != nullptr && fl_value_get_type(args) == FL_VALUE_TYPE_MAP)
            ? fl_value_lookup_string(args, "appId")
            : nullptr;
    const gchar* app_id =
        (app_id_val && fl_value_get_type(app_id_val) == FL_VALUE_TYPE_STRING)
            ? fl_value_get_string(app_id_val)
            : nullptr;
    if (app_id == nullptr || app_id[0] == '\0') {
      response = FL_METHOD_RESPONSE(fl_method_error_response_new(
          "INVALID_ARGS", "Missing required appId.", nullptr));
    } else {
      gboolean alive = FALSE;
      if (self->spawned_windows != nullptr) {
        gpointer existing_val =
            g_hash_table_lookup(self->spawned_windows, app_id);
        if (existing_val != nullptr) {
          GPid pid = GPOINTER_TO_INT(existing_val);
          if (pid > 0 && kill(pid, 0) == 0) {
            alive = TRUE;
          } else {
            if (pid > 0) {
              g_spawn_close_pid(pid);
            }
            g_hash_table_remove(self->spawned_windows, app_id);
          }
        }
      }
      response = FL_METHOD_RESPONSE(
          fl_method_success_response_new(fl_value_new_bool(alive)));
    }
  } else if (g_strcmp0(method, "closeNativeWindow") == 0) {
    FlValue* app_id_val =
        (args != nullptr && fl_value_get_type(args) == FL_VALUE_TYPE_MAP)
            ? fl_value_lookup_string(args, "appId")
            : nullptr;
    const gchar* app_id =
        (app_id_val && fl_value_get_type(app_id_val) == FL_VALUE_TYPE_STRING)
            ? fl_value_get_string(app_id_val)
            : nullptr;
    if (app_id == nullptr || app_id[0] == '\0') {
      response = FL_METHOD_RESPONSE(fl_method_error_response_new(
          "INVALID_ARGS", "Missing required appId.", nullptr));
    } else {
      gboolean closed = FALSE;
      if (self->spawned_windows != nullptr) {
        gpointer existing_val =
            g_hash_table_lookup(self->spawned_windows, app_id);
        if (existing_val != nullptr) {
          GPid pid = GPOINTER_TO_INT(existing_val);
          if (pid > 0) {
            if (kill(pid, 0) == 0) {
              kill(pid, SIGTERM);
            }
            g_spawn_close_pid(pid);
          }
          g_hash_table_remove(self->spawned_windows, app_id);
          closed = TRUE;
        }
      }
      response = FL_METHOD_RESPONSE(
          fl_method_success_response_new(fl_value_new_bool(closed)));
    }
  } else if (g_strcmp0(method, "openExternalUrl") == 0) {
    FlValue* url_val =
        (args != nullptr && fl_value_get_type(args) == FL_VALUE_TYPE_MAP)
            ? fl_value_lookup_string(args, "url")
            : nullptr;
    const gchar* raw_url =
        (url_val && fl_value_get_type(url_val) == FL_VALUE_TYPE_STRING)
            ? fl_value_get_string(url_val)
            : nullptr;
    gboolean opened = FALSE;
    if (raw_url != nullptr) {
      g_autofree gchar* trimmed = g_strstrip(g_strdup(raw_url));
      if (g_ascii_strncasecmp(trimmed, "https://", 8) == 0 &&
          trimmed[8] != '\0' && trimmed[8] != '/') {
        g_autoptr(GError) err = nullptr;
        opened = g_app_info_launch_default_for_uri(trimmed, nullptr, &err);
      }
    }
    response = FL_METHOD_RESPONSE(
        fl_method_success_response_new(fl_value_new_bool(opened)));
  } else if (g_strcmp0(method, "prewarmCompanionOrb") == 0) {
    gboolean ok = ensure_orb_process_spawned(self, TRUE);
    response = FL_METHOD_RESPONSE(
        fl_method_success_response_new(fl_value_new_bool(ok)));
  } else if (g_strcmp0(method, "transitionCompanionOrb") == 0) {
    gboolean docked_external = TRUE;
    gboolean reduced_motion = FALSE;
    const gchar* mascot = self->active_mascot ? self->active_mascot : "ino";
    const gchar* status_label = "";
    double anchor_x = 520.0;
    double anchor_y = 160.0;
    if (args != nullptr && fl_value_get_type(args) == FL_VALUE_TYPE_MAP) {
      FlValue* v = fl_value_lookup_string(args, "dockedExternal");
      if (v && fl_value_get_type(v) == FL_VALUE_TYPE_BOOL) docked_external = fl_value_get_bool(v);
      v = fl_value_lookup_string(args, "reducedMotion");
      if (v && fl_value_get_type(v) == FL_VALUE_TYPE_BOOL) reduced_motion = fl_value_get_bool(v);
      v = fl_value_lookup_string(args, "mascot");
      if (v && fl_value_get_type(v) == FL_VALUE_TYPE_STRING) mascot = fl_value_get_string(v);
      v = fl_value_lookup_string(args, "statusLabel");
      if (v && fl_value_get_type(v) == FL_VALUE_TYPE_STRING) status_label = fl_value_get_string(v);
      v = fl_value_lookup_string(args, "anchorLogicalX");
      if (v && fl_value_get_type(v) == FL_VALUE_TYPE_FLOAT) anchor_x = fl_value_get_float(v);
      v = fl_value_lookup_string(args, "anchorLogicalY");
      if (v && fl_value_get_type(v) == FL_VALUE_TYPE_FLOAT) anchor_y = fl_value_get_float(v);
    }
    if (docked_external) {
      ensure_orb_process_spawned(self, TRUE);
    }
    gint wx = 0, wy = 0, ww = 1040, wh = 720;
    if (self->main_window != nullptr) {
      gtk_window_get_position(self->main_window, &wx, &wy);
      gtk_window_get_size(self->main_window, &ww, &wh);
    }
    constexpr gint kOrbW = 148;
    constexpr gint kOrbH = 164;
    constexpr gint kGap = 16;
    constexpr gint kMargin = 12;
    GdkRectangle work{0, 0, 1920, 1080};
    if (self->main_window != nullptr) {
      GdkDisplay* dpy = gtk_widget_get_display(GTK_WIDGET(self->main_window));
      GdkWindow* gwin = gtk_widget_get_window(GTK_WIDGET(self->main_window));
      if (dpy != nullptr && gwin != nullptr) {
        GdkMonitor* mon = gdk_display_get_monitor_at_window(dpy, gwin);
        if (mon != nullptr) gdk_monitor_get_workarea(mon, &work);
      }
    }
    const gint start_x = wx + static_cast<gint>(lround(anchor_x)) - kOrbW / 2;
    const gint start_y = wy + static_cast<gint>(lround(anchor_y)) - 67;
    gint dock_x = wx + ww + kGap;
    gint dock_y = CLAMP(start_y, work.y + kMargin, work.y + work.height - kOrbH - kMargin);
    if (dock_x + kOrbW > work.x + work.width - kMargin) {
      const gint left_x = wx - kOrbW - kGap;
      if (left_x >= work.x + kMargin) {
        dock_x = left_x;
      } else {
        dock_x = work.x + work.width - kOrbW - 24;
        dock_y = work.y + work.height - kOrbH - 24;
      }
    }
    emit_orb_transition_dbus(
        docked_external ? "stepOut" : "flyBack",
        start_x, start_y,
        docked_external ? dock_x : start_x,
        docked_external ? dock_y : start_y,
        reduced_motion ? 0 : (docked_external ? 480 : 420),
        mascot, status_label);
    response = FL_METHOD_RESPONSE(
        fl_method_success_response_new(fl_value_new_bool(TRUE)));
  } else if (g_strcmp0(method, "setCompanionOrbVisible") == 0) {
    FlValue* visible_val =
        (args != nullptr && fl_value_get_type(args) == FL_VALUE_TYPE_MAP)
            ? fl_value_lookup_string(args, "visible")
            : nullptr;
    if (visible_val == nullptr ||
        fl_value_get_type(visible_val) != FL_VALUE_TYPE_BOOL) {
      response = FL_METHOD_RESPONSE(fl_method_error_response_new(
          "INVALID_ARGS", "Missing required visible bool.", nullptr));
    } else {
      gboolean visible = fl_value_get_bool(visible_val);
      if (visible) {
        gboolean ok = ensure_orb_process_spawned(self, FALSE);
        emit_orb_transition_dbus("showDirect", 0, 0, 0, 0, 0,
                                 self->active_mascot ? self->active_mascot : "ino", "");
        response = FL_METHOD_RESPONSE(
            fl_method_success_response_new(fl_value_new_bool(ok)));
      } else {
        emit_orb_transition_dbus("hideDirect", 0, 0, 0, 0, 0,
                                 self->active_mascot ? self->active_mascot : "ino", "");
        response = FL_METHOD_RESPONSE(
            fl_method_success_response_new(fl_value_new_bool(TRUE)));
      }
    }
  } else if (g_strcmp0(method, "setWindowTitle") == 0) {
    FlValue* title_val =
        (args != nullptr && fl_value_get_type(args) == FL_VALUE_TYPE_MAP)
            ? fl_value_lookup_string(args, "title")
            : nullptr;
    if (title_val == nullptr ||
        fl_value_get_type(title_val) != FL_VALUE_TYPE_STRING) {
      response = FL_METHOD_RESPONSE(fl_method_error_response_new(
          "INVALID_ARGS", "Missing required title.", nullptr));
    } else {
      const gchar* title = fl_value_get_string(title_val);
      if (self->header_bar != nullptr) {
        gtk_header_bar_set_title(self->header_bar, title);
      }
      if (self->main_window != nullptr) {
        gtk_window_set_title(self->main_window, title);
      }
      response = FL_METHOD_RESPONSE(
          fl_method_success_response_new(fl_value_new_bool(TRUE)));
    }
  } else if (g_strcmp0(method, "focusMainWindow") == 0) {
    if (self->is_orb || self->is_console || self->is_secondary) {
      forward_host_command_dbus("focusMainWindow");
    } else if (self->main_window != nullptr) {
      gtk_window_present(self->main_window);
    }
    response = FL_METHOD_RESPONSE(
        fl_method_success_response_new(fl_value_new_bool(TRUE)));
  } else if (g_strcmp0(method, "openChat") == 0 ||
             g_strcmp0(method, "startVoiceRecord") == 0 ||
             g_strcmp0(method, "openSettings") == 0) {
    if (self->is_orb || self->is_console || self->is_secondary) {
      forward_host_command_dbus(method);
    } else {
      if ((g_strcmp0(method, "openChat") == 0 ||
           g_strcmp0(method, "openSettings") == 0) &&
          self->main_window != nullptr) {
        gtk_window_present(self->main_window);
      }
      send_host_command(self, method);
    }
    response = FL_METHOD_RESPONSE(
        fl_method_success_response_new(fl_value_new_bool(TRUE)));
  } else if (g_strcmp0(method, "sendHostCommand") == 0) {
    FlValue* cmd_val =
        (args != nullptr && fl_value_get_type(args) == FL_VALUE_TYPE_MAP)
            ? fl_value_lookup_string(args, "command")
            : nullptr;
    if (cmd_val == nullptr || fl_value_get_type(cmd_val) != FL_VALUE_TYPE_STRING) {
      response = FL_METHOD_RESPONSE(fl_method_error_response_new(
          "INVALID_ARGS", "Missing required command.", nullptr));
    } else {
      const gchar* cmd = fl_value_get_string(cmd_val);
      if (self->is_orb || self->is_console || self->is_secondary) {
        forward_host_command_dbus(cmd);
      } else {
        if ((g_strcmp0(cmd, "openChat") == 0 ||
             g_strcmp0(cmd, "openSettings") == 0) &&
            self->main_window != nullptr) {
          gtk_window_present(self->main_window);
        }
        send_host_command(self, cmd);
      }
      response = FL_METHOD_RESPONSE(
          fl_method_success_response_new(fl_value_new_bool(TRUE)));
    }
  } else if (g_strcmp0(method, "snapOrbToEdge") == 0) {
    snap_orb_to_screen_edge(self->main_window);
    response = FL_METHOD_RESPONSE(
        fl_method_success_response_new(fl_value_new_bool(TRUE)));
  } else if (g_strcmp0(method, "setGlobalHotkey") == 0) {
    FlValue* combo_val =
        (args != nullptr && fl_value_get_type(args) == FL_VALUE_TYPE_MAP)
            ? fl_value_lookup_string(args, "hotkey")
            : nullptr;
    const gchar* combo =
        (combo_val && fl_value_get_type(combo_val) == FL_VALUE_TYPE_STRING)
            ? fl_value_get_string(combo_val)
            : "Ctrl+/";
    gboolean ok = register_portal_or_x11_hotkey(self, combo);
    response = FL_METHOD_RESPONSE(
        fl_method_success_response_new(fl_value_new_bool(ok)));
  } else if (g_strcmp0(method, "setMascot") == 0) {
    FlValue* mascot_val =
        (args != nullptr && fl_value_get_type(args) == FL_VALUE_TYPE_MAP)
            ? fl_value_lookup_string(args, "mascot")
            : nullptr;
    if (mascot_val && fl_value_get_type(mascot_val) == FL_VALUE_TYPE_STRING) {
      g_free(self->active_mascot);
      self->active_mascot = g_strdup(fl_value_get_string(mascot_val));
    }
    response = FL_METHOD_RESPONSE(
        fl_method_success_response_new(fl_value_new_bool(TRUE)));
  } else if (g_strcmp0(method, "setUpdateReady") == 0) {
    FlValue* ready_val =
        (args != nullptr && fl_value_get_type(args) == FL_VALUE_TYPE_MAP)
            ? fl_value_lookup_string(args, "ready")
            : nullptr;
    if (ready_val && fl_value_get_type(ready_val) == FL_VALUE_TYPE_BOOL) {
      self->update_ready = fl_value_get_bool(ready_val);
    }
    response = FL_METHOD_RESPONSE(
        fl_method_success_response_new(fl_value_new_bool(TRUE)));
  } else if (g_strcmp0(method, "hideConsoleWindow") == 0) {
    if (self->is_console && self->main_window != nullptr) {
      gtk_widget_hide(GTK_WIDGET(self->main_window));
    }
    response = FL_METHOD_RESPONSE(
        fl_method_success_response_new(fl_value_new_bool(TRUE)));
  } else if (g_strcmp0(method, "setStartAtLogin") == 0) {
    FlValue* enabled_val =
        (args != nullptr && fl_value_get_type(args) == FL_VALUE_TYPE_MAP)
            ? fl_value_lookup_string(args, "enabled")
            : nullptr;
    if (enabled_val == nullptr ||
        fl_value_get_type(enabled_val) != FL_VALUE_TYPE_BOOL) {
      response = FL_METHOD_RESPONSE(fl_method_error_response_new(
          "INVALID_ARGS", "Missing required enabled bool.", nullptr));
    } else {
      gboolean ok = set_start_at_login(fl_value_get_bool(enabled_val));
      response = FL_METHOD_RESPONSE(
          fl_method_success_response_new(fl_value_new_bool(ok)));
    }
  } else if (g_strcmp0(method, "getStartAtLogin") == 0) {
    response = FL_METHOD_RESPONSE(
        fl_method_success_response_new(fl_value_new_bool(get_start_at_login())));
  } else if (g_strcmp0(method, "pushCompanionState") == 0) {
    const gchar* persona = self->active_mascot ? self->active_mascot : "ino";
    const gchar* state = "idle";
    const gchar* tool = "";
    if (args != nullptr && fl_value_get_type(args) == FL_VALUE_TYPE_MAP) {
      FlValue* v = fl_value_lookup_string(args, "persona");
      if (v && fl_value_get_type(v) == FL_VALUE_TYPE_STRING) persona = fl_value_get_string(v);
      v = fl_value_lookup_string(args, "state");
      if (v && fl_value_get_type(v) == FL_VALUE_TYPE_STRING) state = fl_value_get_string(v);
      v = fl_value_lookup_string(args, "activeToolLabel");
      if (v && fl_value_get_type(v) == FL_VALUE_TYPE_STRING) tool = fl_value_get_string(v);
    }
    emit_companion_state_dbus(persona, state, tool);
    response = FL_METHOD_RESPONSE(
        fl_method_success_response_new(fl_value_new_bool(TRUE)));
  } else if (g_strcmp0(method, "startOrbDrag") == 0) {
    if (self->is_orb && self->main_window != nullptr) {
      GdkDisplay* dpy = gtk_widget_get_display(GTK_WIDGET(self->main_window));
      GdkSeat* seat = dpy ? gdk_display_get_default_seat(dpy) : nullptr;
      GdkDevice* ptr = seat ? gdk_seat_get_pointer(seat) : nullptr;
      if (ptr != nullptr) {
        gint rx = 0, ry = 0;
        gdk_device_get_position(ptr, nullptr, &rx, &ry);
        gtk_window_begin_move_drag(self->main_window, 1, rx, ry, GDK_CURRENT_TIME);
      }
    }
    response = FL_METHOD_RESPONSE(
        fl_method_success_response_new(fl_value_new_bool(TRUE)));
  } else if (g_strcmp0(method, "updatePresenceState") == 0) {
    response = FL_METHOD_RESPONSE(
        fl_method_success_response_new(fl_value_new_bool(TRUE)));
  } else {
    response = FL_METHOD_RESPONSE(fl_method_not_implemented_response_new());
  }

  fl_method_call_respond(method_call, response, nullptr);
}

// Called when first Flutter frame received.
static void first_frame_cb(MyApplication* self, FlView* view) {
  if (!self->start_hidden) {
    gtk_widget_show(gtk_widget_get_toplevel(GTK_WIDGET(view)));
  }
}

static void set_window_icon_from_bundle_if_present(GtkWindow* window) {
  g_autofree gchar* exe = resolve_self_executable();
  if (exe != nullptr) {
    g_autofree gchar* exe_dir = g_path_get_dirname(exe);
    const gchar* candidates[] = {
        g_build_filename(exe_dir, "intochat.png", nullptr),
        g_build_filename(exe_dir, "..", "intochat.png", nullptr),
        g_strdup("/usr/share/icons/hicolor/512x512/apps/intochat.png"),
    };
    gboolean applied = FALSE;
    for (size_t i = 0; i < G_N_ELEMENTS(candidates); ++i) {
      if (!applied && g_file_test(candidates[i], G_FILE_TEST_IS_REGULAR)) {
        applied = gtk_window_set_icon_from_file(window, candidates[i], nullptr);
      }
      g_free(const_cast<gchar*>(candidates[i]));
    }
  }
}

static constexpr const gchar* kSniIntrospectionXml =
    "<node>"
    "  <interface name='org.kde.StatusNotifierItem'>"
    "    <method name='Activate'>"
    "      <arg type='i' name='x' direction='in'/>"
    "      <arg type='i' name='y' direction='in'/>"
    "    </method>"
    "    <method name='SecondaryActivate'>"
    "      <arg type='i' name='x' direction='in'/>"
    "      <arg type='i' name='y' direction='in'/>"
    "    </method>"
    "    <method name='ContextMenu'>"
    "      <arg type='i' name='x' direction='in'/>"
    "      <arg type='i' name='y' direction='in'/>"
    "    </method>"
    "    <property name='Category' type='s' access='read'/>"
    "    <property name='Id' type='s' access='read'/>"
    "    <property name='Title' type='s' access='read'/>"
    "    <property name='Status' type='s' access='read'/>"
    "    <property name='IconName' type='s' access='read'/>"
    "    <property name='ItemIsMenu' type='b' access='read'/>"
    "  </interface>"
    "</node>";

static void sni_method_call_cb(GDBusConnection* connection,
                               const gchar* sender,
                               const gchar* object_path,
                               const gchar* interface_name,
                               const gchar* method_name,
                               GVariant* parameters,
                               GDBusMethodInvocation* invocation,
                               gpointer user_data) {
  auto* self = static_cast<MyApplication*>(user_data);
  if (g_strcmp0(method_name, "Activate") == 0 ||
      g_strcmp0(method_name, "ContextMenu") == 0) {
    if (self->main_window != nullptr) {
      gtk_window_present(self->main_window);
    }
    send_host_command(self, "openChat");
  } else if (g_strcmp0(method_name, "SecondaryActivate") == 0) {
    send_host_command(self, "openConsole");
  }
  g_dbus_method_invocation_return_value(invocation, nullptr);
}

static GVariant* sni_get_property_cb(GDBusConnection* connection,
                                     const gchar* sender,
                                     const gchar* object_path,
                                     const gchar* interface_name,
                                     const gchar* property_name,
                                     GError** error,
                                     gpointer user_data) {
  if (g_strcmp0(property_name, "Category") == 0) {
    return g_variant_new_string("ApplicationStatus");
  }
  if (g_strcmp0(property_name, "Id") == 0) {
    return g_variant_new_string("io.intochat.os");
  }
  if (g_strcmp0(property_name, "Title") == 0) {
    return g_variant_new_string("IntoChat OS");
  }
  if (g_strcmp0(property_name, "Status") == 0) {
    return g_variant_new_string("Active");
  }
  if (g_strcmp0(property_name, "IconName") == 0) {
    return g_variant_new_string("intochat");
  }
  if (g_strcmp0(property_name, "ItemIsMenu") == 0) {
    return g_variant_new_boolean(FALSE);
  }
  return nullptr;
}

static const GDBusInterfaceVTable kSniVTable = {
    sni_method_call_cb,
    sni_get_property_cb,
    nullptr,
    {nullptr},
};

static void install_status_notifier_tray(MyApplication* self) {
  if (self->sni_reg_id != 0) {
    return;
  }
  g_autoptr(GError) err = nullptr;
  GDBusConnection* bus = g_bus_get_sync(G_BUS_TYPE_SESSION, nullptr, &err);
  if (bus == nullptr) {
    return;
  }
  g_autoptr(GDBusNodeInfo) node_info =
      g_dbus_node_info_new_for_xml(kSniIntrospectionXml, &err);
  if (node_info == nullptr || node_info->interfaces == nullptr ||
      node_info->interfaces[0] == nullptr) {
    g_object_unref(bus);
    return;
  }
  guint reg_id = g_dbus_connection_register_object(
      bus, "/StatusNotifierItem", node_info->interfaces[0], &kSniVTable, self,
      nullptr, &err);
  if (reg_id == 0) {
    g_object_unref(bus);
    return;
  }
  self->sni_bus = bus;
  self->sni_reg_id = reg_id;
  g_dbus_connection_call(
      bus, "org.kde.StatusNotifierWatcher", "/StatusNotifierWatcher",
      "org.kde.StatusNotifierWatcher", "RegisterStatusNotifierItem",
      g_variant_new("(s)", "/StatusNotifierItem"), nullptr,
      G_DBUS_CALL_FLAGS_NONE, 2000, nullptr, nullptr, nullptr);
}

static void uninstall_status_notifier_tray(MyApplication* self) {
  if (self->sni_bus != nullptr && self->sni_reg_id != 0) {
    g_dbus_connection_unregister_object(self->sni_bus, self->sni_reg_id);
    self->sni_reg_id = 0;
  }
  g_clear_object(&self->sni_bus);
}

// Implements GApplication::activate.
static void my_application_activate(GApplication* application) {
  MyApplication* self = MY_APPLICATION(application);
  GtkWindow* window =
      GTK_WINDOW(gtk_application_window_new(GTK_APPLICATION(application)));
  self->main_window = window;
  self->header_bar = nullptr;

  const gboolean is_orb =
      has_arg(self->dart_entrypoint_arguments, "--into-window-kind=orb");
  const gboolean is_console =
      has_arg(self->dart_entrypoint_arguments, "--into-window-kind=console");
  self->is_console = is_console;
  self->is_orb = is_orb;
  self->start_hidden =
      has_arg(self->dart_entrypoint_arguments, "--background");
  const char* custom_title =
      find_arg_value(self->dart_entrypoint_arguments, "--into-window-title=");
  const char* app_id_arg =
      find_arg_value(self->dart_entrypoint_arguments, "--into-window-app=");
  const gboolean is_secondary = app_id_arg != nullptr;
  self->is_secondary = is_secondary;
  g_clear_pointer(&self->app_id, g_free);
  if (app_id_arg != nullptr && app_id_arg[0] != '\0') {
    self->app_id = g_strdup(app_id_arg);
  }
  const char* window_title =
      (custom_title != nullptr && custom_title[0] != '\0')
          ? custom_title
          : (is_orb ? "Ino" : (is_console ? "IntoChat Console" : "IntoChat"));

  if (is_orb) {
    gtk_window_set_title(window, window_title);
    gtk_window_set_decorated(window, FALSE);
    gtk_window_set_keep_above(window, TRUE);
    gtk_window_set_skip_taskbar_hint(window, TRUE);
    gtk_window_set_skip_pager_hint(window, TRUE);
    gtk_window_set_resizable(window, FALSE);
    gtk_window_set_default_size(window, 148, 164);
    gtk_widget_set_app_paintable(GTK_WIDGET(window), TRUE);
    GdkScreen* screen = gtk_widget_get_screen(GTK_WIDGET(window));
    if (screen != nullptr) {
      GdkVisual* visual = gdk_screen_get_rgba_visual(screen);
      if (visual != nullptr) {
        gtk_widget_set_visual(GTK_WIDGET(window), visual);
      }
    }
  } else if (is_console) {
    gtk_window_set_title(window, window_title);
    gtk_window_set_decorated(window, FALSE);
    gtk_window_set_keep_above(window, TRUE);
    gtk_window_set_skip_taskbar_hint(window, TRUE);
    gtk_window_set_skip_pager_hint(window, TRUE);
    gtk_window_set_resizable(window, FALSE);
    gtk_window_set_default_size(window, 680, 440);
    gtk_window_set_position(window, GTK_WIN_POS_CENTER);
    gtk_widget_set_app_paintable(GTK_WIDGET(window), TRUE);
    GdkScreen* screen = gtk_widget_get_screen(GTK_WIDGET(window));
    if (screen != nullptr) {
      GdkVisual* visual = gdk_screen_get_rgba_visual(screen);
      if (visual != nullptr) {
        gtk_widget_set_visual(GTK_WIDGET(window), visual);
      }
    }
    g_signal_connect(window, "focus-out-event",
                     G_CALLBACK(console_focus_out_cb), self);
    g_unix_signal_add(SIGUSR1, console_sigusr1_cb, self);
  } else {
    gboolean use_header_bar = TRUE;
#ifdef GDK_WINDOWING_X11
    GdkScreen* screen = gtk_window_get_screen(window);
    if (GDK_IS_X11_SCREEN(screen)) {
      const gchar* wm_name = gdk_x11_screen_get_window_manager_name(screen);
      if (g_strcmp0(wm_name, "GNOME Shell") != 0) {
        use_header_bar = FALSE;
      }
    }
#endif
    if (use_header_bar) {
      GtkHeaderBar* header_bar = GTK_HEADER_BAR(gtk_header_bar_new());
      gtk_widget_show(GTK_WIDGET(header_bar));
      gtk_header_bar_set_title(header_bar, window_title);
      gtk_header_bar_set_show_close_button(header_bar, TRUE);
      gtk_window_set_titlebar(window, GTK_WIDGET(header_bar));
      self->header_bar = header_bar;
    } else {
      gtk_window_set_title(window, window_title);
    }

    const char* w_str = find_arg_value(self->dart_entrypoint_arguments, "--into-window-w=");
    const char* h_str = find_arg_value(self->dart_entrypoint_arguments, "--into-window-h=");
    const char* min_w_str = find_arg_value(self->dart_entrypoint_arguments, "--into-window-min-w=");
    const char* min_h_str = find_arg_value(self->dart_entrypoint_arguments, "--into-window-min-h=");
    gint req_w = (w_str != nullptr && atoi(w_str) > 0) ? atoi(w_str) : 1080;
    gint req_h = (h_str != nullptr && atoi(h_str) > 0) ? atoi(h_str) : 720;
    gint req_min_w = (min_w_str != nullptr && atoi(min_w_str) > 0) ? atoi(min_w_str) : (is_secondary ? 640 : 680);
    gint req_min_h = (min_h_str != nullptr && atoi(min_h_str) > 0) ? atoi(min_h_str) : (is_secondary ? 460 : 500);
    restore_window_geometry(self, window, req_w, req_h, req_min_w, req_min_h);
    g_signal_connect(window, "delete-event",
                     G_CALLBACK(save_window_geometry_cb), self);
  }

  g_autoptr(FlDartProject) project = fl_dart_project_new();
  fl_dart_project_set_dart_entrypoint_arguments(
      project, self->dart_entrypoint_arguments);

  FlView* view = fl_view_new(project);
  GdkRGBA background_color;
  gdk_rgba_parse(&background_color,
                 (is_orb || is_console) ? "#00000000" : "#000000");
  fl_view_set_background_color(view, &background_color);
  gtk_widget_show(GTK_WIDGET(view));
  gtk_container_add(GTK_CONTAINER(window), GTK_WIDGET(view));

  // Show the window when Flutter renders.
  // Requires the view to be realized so we can start rendering.
  g_signal_connect_swapped(view, "first-frame", G_CALLBACK(first_frame_cb),
                           self);
  gtk_widget_realize(GTK_WIDGET(view));

  fl_register_plugins(FL_PLUGIN_REGISTRY(view));

  g_autoptr(FlStandardMethodCodec) codec = fl_standard_method_codec_new();
  self->host_shell_channel = fl_method_channel_new(
      fl_engine_get_binary_messenger(fl_view_get_engine(view)),
      kHostShellChannelName, FL_METHOD_CODEC(codec));
  fl_method_channel_set_method_call_handler(
      self->host_shell_channel, host_shell_method_call_cb, self, nullptr);

  if (is_orb) {
    g_autoptr(GError) bus_err = nullptr;
    g_autoptr(GDBusConnection) bus =
        g_bus_get_sync(G_BUS_TYPE_SESSION, nullptr, &bus_err);
    if (bus != nullptr) {
      self->dbus_companion_state_sub_id = g_dbus_connection_signal_subscribe(
          bus, nullptr, "io.intochat.os.HostShell", "CompanionState",
          "/io/intochat/os/HostShell", nullptr, G_DBUS_SIGNAL_FLAGS_NONE,
          on_dbus_companion_state, self, nullptr);
      self->dbus_orb_transition_sub_id = g_dbus_connection_signal_subscribe(
          bus, nullptr, "io.intochat.os.HostShell", "OrbTransition",
          "/io/intochat/os/HostShell", nullptr, G_DBUS_SIGNAL_FLAGS_NONE,
          on_dbus_orb_transition, self, nullptr);
    }
  } else if (!is_console && !is_secondary) {
    gtk_window_set_default_icon_name("intochat");
    set_window_icon_from_bundle_if_present(window);
    install_status_notifier_tray(self);
    register_portal_or_x11_hotkey(self, "Ctrl+/");
    g_autoptr(GError) bus_err = nullptr;
    g_autoptr(GDBusConnection) bus =
        g_bus_get_sync(G_BUS_TYPE_SESSION, nullptr, &bus_err);
    if (bus != nullptr) {
      self->dbus_host_cmd_sub_id = g_dbus_connection_signal_subscribe(
          bus, nullptr, "io.intochat.os.HostShell", "Command",
          "/io/intochat/os/HostShell", nullptr, G_DBUS_SIGNAL_FLAGS_NONE,
          on_dbus_host_command, self, nullptr);
    }
  }

  gtk_widget_grab_focus(GTK_WIDGET(view));
}

// Implements GApplication::local_command_line.
static gboolean my_application_local_command_line(GApplication* application,
                                                  gchar*** arguments,
                                                  int* exit_status) {
  MyApplication* self = MY_APPLICATION(application);
  // Strip out the first argument as it is the binary name.
  self->dart_entrypoint_arguments = g_strdupv(*arguments + 1);

  g_autoptr(GError) error = nullptr;
  if (!g_application_register(application, nullptr, &error)) {
    g_warning("Failed to register: %s", error->message);
    *exit_status = 1;
    return TRUE;
  }

  g_application_activate(application);
  *exit_status = 0;

  return TRUE;
}

// Implements GApplication::startup.
static void my_application_startup(GApplication* application) {
  G_APPLICATION_CLASS(my_application_parent_class)->startup(application);
}

// Implements GApplication::shutdown.
static void my_application_shutdown(GApplication* application) {
  MyApplication* self = MY_APPLICATION(application);
  uninstall_status_notifier_tray(self);
#ifdef GDK_WINDOWING_X11
  unregister_x11_hotkey(self);
#endif
  kill_orb_if_running(self);
  kill_console_if_running(self);
  terminate_spawned_windows(self);
  G_APPLICATION_CLASS(my_application_parent_class)->shutdown(application);
}

// Implements GObject::dispose.
static void my_application_dispose(GObject* object) {
  MyApplication* self = MY_APPLICATION(object);
  uninstall_status_notifier_tray(self);
#ifdef GDK_WINDOWING_X11
  unregister_x11_hotkey(self);
#endif
  kill_orb_if_running(self);
  kill_console_if_running(self);
  terminate_spawned_windows(self);
  if (self->orb_anim_timer_id != 0) {
    g_source_remove(self->orb_anim_timer_id);
    self->orb_anim_timer_id = 0;
  }
  g_clear_pointer(&self->orb_anim_mascot, g_free);
  g_clear_pointer(&self->orb_anim_label, g_free);
  g_clear_pointer(&self->spawned_windows, g_hash_table_destroy);
  g_clear_pointer(&self->app_id, g_free);
  g_clear_pointer(&self->active_mascot, g_free);
  g_clear_object(&self->host_shell_channel);
  g_clear_pointer(&self->dart_entrypoint_arguments, g_strfreev);
  G_OBJECT_CLASS(my_application_parent_class)->dispose(object);
}

static void my_application_class_init(MyApplicationClass* klass) {
  G_APPLICATION_CLASS(klass)->activate = my_application_activate;
  G_APPLICATION_CLASS(klass)->local_command_line =
      my_application_local_command_line;
  G_APPLICATION_CLASS(klass)->startup = my_application_startup;
  G_APPLICATION_CLASS(klass)->shutdown = my_application_shutdown;
  G_OBJECT_CLASS(klass)->dispose = my_application_dispose;
}

static void my_application_init(MyApplication* self) {
  self->main_window = nullptr;
  self->header_bar = nullptr;
  self->host_shell_channel = nullptr;
  self->orb_pid = 0;
  self->console_pid = 0;
  self->spawned_windows =
      g_hash_table_new_full(g_str_hash, g_str_equal, g_free, nullptr);
  self->app_id = nullptr;
  self->is_console = FALSE;
  self->x11_hotkey_grabbed = FALSE;
  self->x11_hotkey_keycode = 0;
  self->x11_hotkey_mods = 0;
  self->update_ready = FALSE;
  self->active_mascot = g_strdup("Ino");
  self->sni_bus = nullptr;
  self->sni_reg_id = 0;
}

MyApplication* my_application_new() {
  // Set the program name to the application ID, which helps various systems
  // like GTK and desktop environments map this running application to its
  // corresponding .desktop file. This ensures better integration by allowing
  // the application to be recognized beyond its binary name.
  g_set_prgname(APPLICATION_ID);

  return MY_APPLICATION(g_object_new(my_application_get_type(),
                                     "application-id", APPLICATION_ID, "flags",
                                     G_APPLICATION_NON_UNIQUE, nullptr));
}
