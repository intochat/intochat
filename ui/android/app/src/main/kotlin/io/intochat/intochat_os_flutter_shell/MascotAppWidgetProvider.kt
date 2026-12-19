package io.intochat.intochat_os_flutter_shell

import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.widget.RemoteViews

/**
 * 2x2 and 4x2 Home Screen widget for IntoChat living mascots (Ino / Sizzy / Yasya)
 * with 1-tap intochat://voice and intochat://chat deep-link PendingIntents.
 */
class MascotAppWidgetProvider : AppWidgetProvider() {

    override fun onUpdate(
        context: Context,
        appWidgetManager: AppWidgetManager,
        appWidgetIds: IntArray
    ) {
        val prefs = context.getSharedPreferences(PREFS_NAME, Context.MODE_PRIVATE)
        val persona = prefs.getString(KEY_PERSONA, "Ino") ?: "Ino"
        val status = prefs.getString(KEY_STATUS, "Ready") ?: "Ready"

        for (widgetId in appWidgetIds) {
            val views = RemoteViews(context.packageName, R.layout.mascot_widget)
            views.setTextViewText(R.id.mascot_name, persona)
            views.setTextViewText(R.id.mascot_status, status)

            val voiceIntent = Intent(
                Intent.ACTION_VIEW,
                Uri.parse("intochat://voice?persona=${persona.lowercase()}")
            ).apply {
                flags = Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP
            }
            val voicePending = PendingIntent.getActivity(
                context,
                1001,
                voiceIntent,
                PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
            )
            views.setOnClickPendingIntent(R.id.mascot_btn_voice, voicePending)

            val chatIntent = Intent(
                Intent.ACTION_VIEW,
                Uri.parse("intochat://chat?persona=${persona.lowercase()}")
            ).apply {
                flags = Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP
            }
            val chatPending = PendingIntent.getActivity(
                context,
                1002,
                chatIntent,
                PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
            )
            views.setOnClickPendingIntent(R.id.mascot_btn_chat, chatPending)

            appWidgetManager.updateAppWidget(widgetId, views)
        }
    }

    companion object {
        const val PREFS_NAME = "intochat_mascot_widget"
        const val KEY_PERSONA = "mascot.persona"
        const val KEY_STATUS = "mascot.status"
    }
}
