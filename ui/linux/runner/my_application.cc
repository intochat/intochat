#include "my_application.h"

#include <flutter_linux/flutter_linux.h>
#include <signal.h>
#include <string.h>
#include <sys/types.h>
#include <unistd.h>
#ifdef GDK_WINDOWING_X11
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
        g_autofree gchar* exe = resolve_self_executable();
        g_autofree gchar* app_arg =
            g_strdup_printf("--into-window-app=%s", app_id);
        g_autofree gchar* title_arg =
            g_strdup_printf("--into-window-title=%s", title);
        g_autofree gchar* uri_arg =
            (uri != nullptr && uri[0] != '\0')
                ? g_strdup_printf("--into-window-uri=%s", uri)
                : nullptr;

        gchar* argv[5];
        int idx = 0;
        argv[idx++] = exe;
        argv[idx++] = app_arg;
        argv[idx++] = title_arg;
        if (uri_arg != nullptr) {
          argv[idx++] = uri_arg;
        }
        argv[idx] = nullptr;

        g_autoptr(GError) error = nullptr;
        gboolean spawned =
            exe != nullptr &&
            g_spawn_async(nullptr, argv, nullptr, G_SPAWN_DEFAULT, nullptr,
                          nullptr, nullptr, &error);
        response = FL_METHOD_RESPONSE(
            fl_method_success_response_new(fl_value_new_bool(spawned)));
      }
    }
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
        if (self->orb_pid <= 0 || kill(self->orb_pid, 0) != 0) {
          kill_orb_if_running(self);
          g_autofree gchar* exe = resolve_self_executable();
          gchar* argv[3] = {exe, const_cast<gchar*>("--into-window-kind=orb"),
                            nullptr};
          GPid pid = 0;
          g_autoptr(GError) error = nullptr;
          if (exe != nullptr &&
              g_spawn_async(nullptr, argv, nullptr, G_SPAWN_DO_NOT_REAP_CHILD,
                            nullptr, nullptr, &pid, &error)) {
            self->orb_pid = pid;
          }
        }
        response = FL_METHOD_RESPONSE(fl_method_success_response_new(
            fl_value_new_bool(self->orb_pid > 0)));
      } else {
        kill_orb_if_running(self);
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
    if (self->main_window != nullptr) {
      gtk_window_present(self->main_window);
    }
    response = FL_METHOD_RESPONSE(
        fl_method_success_response_new(fl_value_new_bool(TRUE)));
  } else if (g_strcmp0(method, "updatePresenceState") == 0 ||
             g_strcmp0(method, "startOrbDrag") == 0) {
    response = FL_METHOD_RESPONSE(
        fl_method_success_response_new(fl_value_new_bool(TRUE)));
  } else {
    response = FL_METHOD_RESPONSE(fl_method_not_implemented_response_new());
  }

  fl_method_call_respond(method_call, response, nullptr);
}

// Called when first Flutter frame received.
static void first_frame_cb(MyApplication* self, FlView* view) {
  gtk_widget_show(gtk_widget_get_toplevel(GTK_WIDGET(view)));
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
  const char* custom_title =
      find_arg_value(self->dart_entrypoint_arguments, "--into-window-title=");
  const gboolean is_secondary =
      find_arg_value(self->dart_entrypoint_arguments, "--into-window-app=") !=
      nullptr;
  const char* window_title =
      (custom_title != nullptr && custom_title[0] != '\0')
          ? custom_title
          : (is_orb ? "Ino" : "IntoChat");

  if (is_orb) {
    gtk_window_set_title(window, window_title);
    gtk_window_set_decorated(window, FALSE);
    gtk_window_set_keep_above(window, TRUE);
    gtk_window_set_skip_taskbar_hint(window, TRUE);
    gtk_window_set_skip_pager_hint(window, TRUE);
    gtk_window_set_resizable(window, FALSE);
    gtk_window_set_default_size(window, 88, 88);
    gtk_widget_set_app_paintable(GTK_WIDGET(window), TRUE);
    GdkScreen* screen = gtk_widget_get_screen(GTK_WIDGET(window));
    if (screen != nullptr) {
      GdkVisual* visual = gdk_screen_get_rgba_visual(screen);
      if (visual != nullptr) {
        gtk_widget_set_visual(GTK_WIDGET(window), visual);
      }
    }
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

    if (is_secondary) {
      gtk_window_set_default_size(window, 1120, 760);
    } else {
      gtk_window_set_default_size(window, 1280, 720);
    }
  }

  g_autoptr(FlDartProject) project = fl_dart_project_new();
  fl_dart_project_set_dart_entrypoint_arguments(
      project, self->dart_entrypoint_arguments);

  FlView* view = fl_view_new(project);
  GdkRGBA background_color;
  gdk_rgba_parse(&background_color, is_orb ? "#00000000" : "#000000");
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
  kill_orb_if_running(self);
  G_APPLICATION_CLASS(my_application_parent_class)->shutdown(application);
}

// Implements GObject::dispose.
static void my_application_dispose(GObject* object) {
  MyApplication* self = MY_APPLICATION(object);
  kill_orb_if_running(self);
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
