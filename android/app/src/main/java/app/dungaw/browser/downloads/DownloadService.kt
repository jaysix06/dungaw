package app.dungaw.browser.downloads

import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Build
import android.os.IBinder
import android.os.SystemClock
import androidx.core.app.NotificationCompat
import androidx.core.app.NotificationManagerCompat
import androidx.core.app.ServiceCompat
import androidx.core.content.ContextCompat
import app.dungaw.MainActivity
import app.dungaw.R

/**
 * Keeps Dungaw running while files download with the app in the background, with one quiet
 * notification for everything in progress. It stops itself when nothing is left running.
 */
class DownloadService : Service() {
    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (Downloads.running.isEmpty()) {
            stopSelf()
            return START_NOT_STICKY
        }
        val type = if (Build.VERSION.SDK_INT >= 29) ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC else 0
        ServiceCompat.startForeground(this, PROGRESS, progress(this), type)
        return START_NOT_STICKY
    }

    /** Android ends long background transfers after some hours: they pause, to be resumed by hand. */
    override fun onTimeout(startId: Int, fgsType: Int) {
        android.os.Handler(mainLooper).post { Downloads.running.forEach(Downloads::pause) }
        stopSelf()
    }

    companion object {
        private const val CHANNEL = "downloads"
        private const val PROGRESS = 1
        private var started = false
        private var lastUpdate = 0L

        private fun channel(context: Context) {
            if (Build.VERSION.SDK_INT < 26) return
            val nm = context.getSystemService(NotificationManager::class.java)
            if (nm.getNotificationChannel(CHANNEL) == null) {
                nm.createNotificationChannel(NotificationChannel(CHANNEL, "Downloads", NotificationManager.IMPORTANCE_LOW))
            }
        }

        private fun openApp(context: Context): PendingIntent = PendingIntent.getActivity(
            context, 0,
            Intent(context, MainActivity::class.java).setAction(MainActivity.SHOW_DOWNLOADS).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP),
            PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
        )

        private fun progress(context: Context): android.app.Notification {
            channel(context)
            val running = Downloads.running
            val total = running.sumOf { it.total.coerceAtLeast(0) }
            val received = running.sumOf { it.received }
            val known = running.all { it.total > 0 }
            val title = if (running.size == 1) running[0].name else "Downloading ${running.size} files"
            val text = if (known && total > 0) "${sizeLabel(received)} of ${sizeLabel(total)}" else sizeLabel(received)
            return NotificationCompat.Builder(context, CHANNEL)
                .setSmallIcon(R.drawable.ic_stat_download)
                .setContentTitle(title)
                .setContentText(text)
                .setOnlyAlertOnce(true)
                .setOngoing(true)
                .setSilent(true)
                .setProgress(100, if (known && total > 0) (received * 100 / total).toInt() else 0, !known)
                .setContentIntent(openApp(context))
                .setForegroundServiceBehavior(NotificationCompat.FOREGROUND_SERVICE_IMMEDIATE)
                .build()
        }

        /** Starts, updates or stops the service to match what's running. */
        fun refresh(context: Context) {
            val running = Downloads.running.isNotEmpty()
            if (running && !started) {
                started = true
                runCatching { ContextCompat.startForegroundService(context, Intent(context, DownloadService::class.java)) }
            } else if (!running && started) {
                started = false
                context.stopService(Intent(context, DownloadService::class.java))
            } else if (running) {
                val now = SystemClock.elapsedRealtime()
                if (now - lastUpdate < 1000) return
                lastUpdate = now
                runCatching { NotificationManagerCompat.from(context).notify(PROGRESS, progress(context)) }
            }
        }

        /** A finished file gets a notification of its own; tapping it opens the file. */
        fun finished(context: Context, d: Download) {
            val uri = d.uri ?: return
            channel(context)
            val view = Intent(Intent.ACTION_VIEW).setDataAndType(uri, d.mime).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
            val open = PendingIntent.getActivity(context, d.id.toInt(), view, PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
            val n = NotificationCompat.Builder(context, CHANNEL)
                .setSmallIcon(R.drawable.ic_stat_download)
                .setContentTitle(d.name)
                .setContentText("Downloaded · ${sizeLabel(d.total)}")
                .setAutoCancel(true)
                .setContentIntent(open)
                .build()
            runCatching { NotificationManagerCompat.from(context).notify(1000 + d.id.toInt(), n) }
        }
    }
}
