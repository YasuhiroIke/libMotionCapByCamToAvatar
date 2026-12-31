package poselab;

import android.content.ContentResolver;
import android.content.ContentValues;
import android.content.Context;
import android.net.Uri;
import android.os.Environment;
import android.provider.MediaStore;
import android.util.Log;
import java.io.*;
import java.util.zip.CRC32;
import java.util.zip.ZipEntry;
import java.util.zip.ZipOutputStream;

// Unity から録画ごとに起動。 / One worker per selected PoseLab recording.
public final class PoseLabExport extends Thread {
    private final ContentResolver resolver;
    private final File folder;
    private volatile int status; // 0 running, 1 saved, -1 failed

    public PoseLabExport(Context context, String path) {
        super("PoseLabExport");
        resolver = context.getContentResolver();
        folder = new File(path);
    }

    public int getStatus() { return status; }

    // 完成後にだけ公開する。 / Publish only after the ZIP is fully closed.
    @Override public void run() {
        Uri uri = null;
        try {
            ContentValues values = new ContentValues();
            values.put(MediaStore.MediaColumns.DISPLAY_NAME, "PoseLab_" + folder.getName() + ".zip");
            values.put(MediaStore.MediaColumns.MIME_TYPE, "application/zip");
            values.put(MediaStore.MediaColumns.RELATIVE_PATH, Environment.DIRECTORY_DOWNLOADS + "/");
            values.put(MediaStore.MediaColumns.IS_PENDING, 1);
            uri = resolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, values);
            if (uri == null) throw new IOException("Cannot create download");
            try (OutputStream out = resolver.openOutputStream(uri)) {
                if (out == null) throw new IOException("Cannot open download");
                writeArchive(folder, out);
            }
            values.clear();
            values.put(MediaStore.MediaColumns.IS_PENDING, 0);
            if (resolver.update(uri, values, null, null) != 1)
                throw new IOException("Cannot publish download");
            status = 1;
        } catch (Exception e) {
            Log.e("PoseLab", "Export failed", e);
            if (uri != null) {
                try { resolver.delete(uri, null, null); }
                catch (Exception cleanup) { Log.w("PoseLab", "Pending ZIP cleanup failed", cleanup); }
            }
            status = -1;
        }
    }

    // 日時フォルダと必要な3ファイルだけを保存。 / Preserve the session folder, excluding caches.
    static void writeArchive(File folder, OutputStream output) throws IOException {
        byte[] buffer = new byte[65536];
        try (ZipOutputStream zip = new ZipOutputStream(new BufferedOutputStream(output))) {
            for (String name : new String[]{"camera.mjpeg", "poses.jsonl", "summary.csv"}) {
                File file = new File(folder, name);
                ZipEntry entry = new ZipEntry(folder.getName() + "/" + name);
                // JPEG は再圧縮しない。 / STORED entries need the CRC before their header.
                if (name.equals("camera.mjpeg")) {
                    CRC32 crc = new CRC32();
                    try (InputStream in = new FileInputStream(file)) {
                        for (int n; (n = in.read(buffer)) != -1;) crc.update(buffer, 0, n);
                    }
                    entry.setMethod(ZipEntry.STORED);
                    entry.setSize(file.length());
                    entry.setCompressedSize(file.length());
                    entry.setCrc(crc.getValue());
                }
                zip.putNextEntry(entry);
                try (InputStream in = new FileInputStream(file)) {
                    for (int n; (n = in.read(buffer)) != -1;) zip.write(buffer, 0, n);
                }
                zip.closeEntry();
            }
        }
    }
}
