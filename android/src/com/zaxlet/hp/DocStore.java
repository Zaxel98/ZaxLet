package com.zaxlet.hp;

import android.content.ContentValues;
import android.content.Context;
import android.content.Intent;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Canvas;
import android.graphics.Paint;
import android.graphics.pdf.PdfDocument;
import android.net.Uri;
import android.os.Build;
import android.os.Environment;
import android.provider.MediaStore;
import org.json.JSONArray;
import org.json.JSONObject;
import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileInputStream;
import java.io.FileOutputStream;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.nio.charset.StandardCharsets;
import java.text.SimpleDateFormat;
import java.util.ArrayList;
import java.util.Date;
import java.util.Locale;

/** Local storage, PDF/JPG export, PC upload, and PC OCR for scanned documents. */
public final class DocStore {
    public static final class Doc {
        public String id;
        public String title;
        public long updated;
        public final ArrayList<String> pages = new ArrayList<>();
    }

    private final File root;
    private final File metaFile;

    public DocStore(Context ctx) {
        File ext = ctx.getExternalFilesDir("scans");
        root = ext != null ? ext : new File(ctx.getFilesDir(), "scans");
        if (!root.exists()) root.mkdirs();
        metaFile = new File(root, "meta.json");
    }

    public ArrayList<Doc> list() {
        ArrayList<Doc> out = new ArrayList<>();
        if (!metaFile.exists()) return out;
        try {
            byte[] b = readAll(metaFile);
            JSONArray arr = new JSONArray(new String(b, StandardCharsets.UTF_8));
            for (int i = 0; i < arr.length(); i++) {
                JSONObject o = arr.getJSONObject(i);
                Doc d = new Doc();
                d.id = o.optString("id");
                d.title = o.optString("title", "Dokumen");
                d.updated = o.optLong("updated", 0);
                JSONArray ps = o.optJSONArray("pages");
                if (ps != null) for (int j = 0; j < ps.length(); j++) {
                    String fn = ps.optString(j);
                    if (new File(root, fn).exists()) d.pages.add(fn);
                }
                if (!d.id.isEmpty()) out.add(d);
            }
        } catch (Exception ignored) {}
        return out;
    }

    public void saveAll(ArrayList<Doc> docs) {
        try {
            JSONArray arr = new JSONArray();
            for (Doc d : docs) {
                JSONObject o = new JSONObject();
                o.put("id", d.id);
                o.put("title", d.title);
                o.put("updated", d.updated);
                JSONArray ps = new JSONArray();
                for (String p : d.pages) ps.put(p);
                o.put("pages", ps);
                arr.put(o);
            }
            try (FileOutputStream fos = new FileOutputStream(metaFile)) {
                fos.write(arr.toString().getBytes(StandardCharsets.UTF_8));
            }
        } catch (Exception ignored) {}
    }

    public Doc create(String title) {
        Doc d = new Doc();
        d.id = "doc_" + System.currentTimeMillis();
        d.title = (title == null || title.trim().isEmpty())
                ? "Scan " + new SimpleDateFormat("dd-MM HH.mm", Locale.US).format(new Date())
                : title.trim();
        d.updated = System.currentTimeMillis();
        return d;
    }

    public File pageFile(String name) { return new File(root, name); }

    public String addPage(Doc d, Bitmap bmp) throws Exception {
        String name = d.id + "_p" + System.currentTimeMillis() + ".jpg";
        try (FileOutputStream fos = new FileOutputStream(pageFile(name))) {
            bmp.compress(Bitmap.CompressFormat.JPEG, 90, fos);
        }
        d.pages.add(name);
        d.updated = System.currentTimeMillis();
        return name;
    }

    public void deleteDocFiles(Doc d) {
        for (String p : d.pages) pageFile(p).delete();
    }

    public File buildPdfFile(Doc d) throws Exception {
        PdfDocument pdf = new PdfDocument();
        try {
            Paint paint = new Paint(Paint.FILTER_BITMAP_FLAG);
            for (int i = 0; i < d.pages.size(); i++) {
                Bitmap b = BitmapFactory.decodeFile(pageFile(d.pages.get(i)).getAbsolutePath());
                if (b == null) continue;
                int pw = 1240;
                int ph = Math.max(200, (int) Math.round(b.getHeight() * (pw / (double) b.getWidth())));
                PdfDocument.PageInfo info = new PdfDocument.PageInfo.Builder(pw, ph, i + 1).create();
                PdfDocument.Page pg = pdf.startPage(info);
                Canvas c = pg.getCanvas();
                c.drawBitmap(b, null, new android.graphics.Rect(0, 0, pw, ph), paint);
                pdf.finishPage(pg);
                b.recycle();
            }
            File out = new File(root, safeName(d.title) + ".pdf");
            try (FileOutputStream fos = new FileOutputStream(out)) {
                pdf.writeTo(fos);
            }
            return out;
        } finally {
            pdf.close();
        }
    }

    public String saveToDownloads(Context ctx, byte[] bytes, String fileName, String mime) throws Exception {
        if (Build.VERSION.SDK_INT >= 29) {
            ContentValues cv = new ContentValues();
            cv.put(MediaStore.Downloads.DISPLAY_NAME, fileName);
            cv.put(MediaStore.Downloads.MIME_TYPE, mime);
            cv.put(MediaStore.Downloads.RELATIVE_PATH, Environment.DIRECTORY_DOWNLOADS + "/ZaxLet");
            Uri u = ctx.getContentResolver().insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, cv);
            if (u == null) throw new IllegalStateException("Gagal membuat file di Downloads");
            try (OutputStream os = ctx.getContentResolver().openOutputStream(u)) {
                os.write(bytes);
            }
            return "Download/ZaxLet/" + fileName;
        }
        File dir = new File(Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS), "ZaxLet");
        if (!dir.exists()) dir.mkdirs();
        File f = new File(dir, fileName);
        try (FileOutputStream fos = new FileOutputStream(f)) { fos.write(bytes); }
        return f.getAbsolutePath();
    }

    public String sendToPc(byte[] bytes, String fileName) throws Exception {
        if (!Net.paired()) throw new IllegalStateException("HP belum dipasangkan dengan PC");
        javax.net.ssl.SSLSocket probe = Net.connect();
        if (probe == null) throw new IllegalStateException("Tidak dapat terhubung ke ZaxLet PC");
        try { probe.close(); } catch (Exception ignored) {}
        HttpURLConnection c = Net.http("/u?n=" + Uri.encode(fileName), "POST");
        c.setFixedLengthStreamingMode(bytes.length);
        try (OutputStream os = c.getOutputStream()) { os.write(bytes); }
        int code = c.getResponseCode();
        c.disconnect();
        if (code != 200) throw new IllegalStateException("Gagal mengirim ke PC (" + code + ")");
        return "Terkirim ke Shelf PC: " + fileName;
    }

    public String ocrViaPc(Bitmap bmp) throws Exception {
        if (!Net.paired()) throw new IllegalStateException("OCR memakai Windows di PC: HP belum dipasangkan dengan PC.");
        javax.net.ssl.SSLSocket probe = Net.connect();
        if (probe == null) throw new IllegalStateException("OCR memakai Windows di PC: PC tidak tersambung.");
        try { probe.close(); } catch (Exception ignored) {}
        ByteArrayOutputStream bos = new ByteArrayOutputStream();
        bmp.compress(Bitmap.CompressFormat.JPEG, 90, bos);
        byte[] bytes = bos.toByteArray();
        HttpURLConnection c = Net.http("/ocr", "POST");
        c.setFixedLengthStreamingMode(bytes.length);
        try (OutputStream os = c.getOutputStream()) { os.write(bytes); }
        int code = c.getResponseCode();
        InputStream is = code >= 400 ? c.getErrorStream() : c.getInputStream();
        String body = is == null ? "" : new String(readAll(is), StandardCharsets.UTF_8);
        c.disconnect();
        if (code != 200) throw new IllegalStateException(body.isEmpty() ? ("OCR gagal (" + code + ")") : body);
        return body;
    }

    public static byte[] readAll(File f) throws Exception {
        try (FileInputStream fis = new FileInputStream(f)) { return readAll(fis); }
    }

    static byte[] readAll(InputStream is) throws Exception {
        ByteArrayOutputStream bos = new ByteArrayOutputStream();
        byte[] buf = new byte[16384];
        int n;
        while ((n = is.read(buf)) > 0) bos.write(buf, 0, n);
        return bos.toByteArray();
    }

    public static String safeName(String s) {
        String clean = (s == null ? "Dokumen" : s).replaceAll("[\\\\/:*?\"<>|]", "_").trim();
        return clean.isEmpty() ? "Dokumen" : clean;
    }
}
