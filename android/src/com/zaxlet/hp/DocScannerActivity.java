package com.zaxlet.hp;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.ContentValues;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.SurfaceTexture;
import android.hardware.Camera;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Environment;
import android.provider.MediaStore;
import android.view.Gravity;
import android.view.MotionEvent;
import android.view.TextureView;
import android.view.View;
import android.widget.Button;
import android.widget.EditText;
import android.widget.FrameLayout;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;
import android.widget.Toast;
import java.io.File;
import java.io.InputStream;
import java.io.OutputStream;
import java.util.ArrayList;

/** Document scanner: camera capture or gallery import, 4-corner perspective crop, filters, multi-page PDF/JPG export, PC upload & PC OCR. */
public final class DocScannerActivity extends Activity {
    private static final int REQ_CAM = 41;
    private static final int REQ_PICK = 42;

    private DocStore store;
    private ArrayList<DocStore.Doc> docs;
    private DocStore.Doc curDoc;

    private LinearLayout root;
    private TextView statusTxt, docTitleTxt, pageInfoTxt;
    private FrameLayout stageHost;
    private ImageView previewImg;
    private CropOverlay overlay;
    private TextureView camView;
    private Camera cam;
    private LinearLayout camPanel, editPanel, pagesRow, docsList;

    private Bitmap rawBmp, workBmp;
    private int filterMode = 1; // 0=Asli, 1=Warna, 2=Abu-abu, 3=Hitam putih
    private int activePage = -1;

    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        getWindow().setStatusBarColor(Ui.BG);
        store = new DocStore(this);
        docs = store.list();
        if (docs.isEmpty()) {
            curDoc = store.create(null);
            docs.add(curDoc);
            store.saveAll(docs);
        } else {
            curDoc = docs.get(0);
        }

        root = Ui.page(this, "Scanner Dokumen");
        LinearLayout top = Ui.card(root, "Scanner Dokumen");
        docTitleTxt = Ui.text(this, "", 14, Ui.TEXT, true);
        top.addView(docTitleTxt);
        statusTxt = Ui.text(this, "Ambil foto atau pilih gambar dari galeri.", 12, Ui.DIM, false);
        top.addView(statusTxt, Ui.gap(this, 4));

        LinearLayout srcRow = new LinearLayout(this);
        srcRow.addView(smallBtn("Kamera", true, v -> openCamera()), new LinearLayout.LayoutParams(0, -2, 1f));
        View sp1 = new View(this);
        srcRow.addView(sp1, new LinearLayout.LayoutParams(Ui.dp(this, 8), 1));
        srcRow.addView(smallBtn("Galeri", false, v -> pickGallery()), new LinearLayout.LayoutParams(0, -2, 1f));
        View sp2 = new View(this);
        srcRow.addView(sp2, new LinearLayout.LayoutParams(Ui.dp(this, 8), 1));
        srcRow.addView(smallBtn("Dokumen baru", false, v -> newDoc()), new LinearLayout.LayoutParams(0, -2, 1f));
        top.addView(srcRow, Ui.gap(this, 8));

        stageHost = new FrameLayout(this);
        stageHost.setBackgroundColor(Color.BLACK);
        LinearLayout.LayoutParams slp = new LinearLayout.LayoutParams(-1, Ui.dp(this, 300));
        slp.topMargin = Ui.dp(this, 8);
        previewImg = new ImageView(this);
        previewImg.setScaleType(ImageView.ScaleType.FIT_CENTER);
        overlay = new CropOverlay(this);
        overlay.setVisibility(View.GONE);
        camView = new TextureView(this);
        camView.setVisibility(View.GONE);
        stageHost.addView(previewImg, new FrameLayout.LayoutParams(-1, -1));
        stageHost.addView(overlay, new FrameLayout.LayoutParams(-1, -1));
        stageHost.addView(camView, new FrameLayout.LayoutParams(-1, -1));
        top.addView(stageHost, slp);

        camPanel = new LinearLayout(this);
        camPanel.setVisibility(View.GONE);
        camPanel.addView(smallBtn("Ambil Foto", true, v -> snapCamera()), new LinearLayout.LayoutParams(0, -2, 1f));
        View spc = new View(this);
        camPanel.addView(spc, new LinearLayout.LayoutParams(Ui.dp(this, 8), 1));
        camPanel.addView(smallBtn("Batal", false, v -> closeCamera()), new LinearLayout.LayoutParams(0, -2, 1f));
        top.addView(camPanel, Ui.gap(this, 8));

        editPanel = new LinearLayout(this);
        editPanel.setOrientation(LinearLayout.VERTICAL);
        editPanel.setVisibility(View.GONE);

        LinearLayout cropRow = new LinearLayout(this);
        cropRow.addView(smallBtn("Deteksi", false, v -> autoDetect()), new LinearLayout.LayoutParams(0, -2, 1f));
        cropRow.addView(smallBtn("Potong", true, v -> applyCrop()), new LinearLayout.LayoutParams(0, -2, 1f));
        cropRow.addView(smallBtn("Putar 90°", false, v -> rotateWork()), new LinearLayout.LayoutParams(0, -2, 1f));
        editPanel.addView(cropRow, Ui.gap(this, 6));

        LinearLayout fRow = new LinearLayout(this);
        String[] fNames = {"Asli", "Warna", "Abu", "B&W"};
        for (int i = 0; i < fNames.length; i++) {
            final int m = i;
            fRow.addView(smallBtn(fNames[i], false, v -> applyFilter(m)), new LinearLayout.LayoutParams(0, -2, 1f));
        }
        editPanel.addView(fRow, Ui.gap(this, 6));
        editPanel.addView(Ui.button(this, "Simpan halaman ke dokumen", true, v -> saveCurrentPage()), Ui.gap(this, 8));
        top.addView(editPanel);

        LinearLayout pgCard = Ui.card(root, "Halaman dokumen ini");
        pageInfoTxt = Ui.text(this, "", 12, Ui.DIM, false);
        pgCard.addView(pageInfoTxt);
        pagesRow = new LinearLayout(this);
        pagesRow.setOrientation(LinearLayout.VERTICAL);
        pgCard.addView(pagesRow, Ui.gap(this, 6));

        LinearLayout act1 = new LinearLayout(this);
        act1.addView(smallBtn("Simpan PDF", true, v -> exportPdf(false)), new LinearLayout.LayoutParams(0, -2, 1f));
        act1.addView(smallBtn("Simpan JPG", false, v -> exportJpg()), new LinearLayout.LayoutParams(0, -2, 1f));
        act1.addView(smallBtn("Bagikan", false, v -> sharePdf()), new LinearLayout.LayoutParams(0, -2, 1f));
        pgCard.addView(act1, Ui.gap(this, 8));

        LinearLayout act2 = new LinearLayout(this);
        act2.addView(smallBtn("Kirim ke PC", false, v -> exportPdf(true)), new LinearLayout.LayoutParams(0, -2, 1f));
        act2.addView(smallBtn("OCR lewat PC", false, v -> runOcr()), new LinearLayout.LayoutParams(0, -2, 1f));
        pgCard.addView(act2, Ui.gap(this, 6));

        LinearLayout listCard = Ui.card(root, "Dokumen tersimpan");
        docsList = new LinearLayout(this);
        docsList.setOrientation(LinearLayout.VERTICAL);
        listCard.addView(docsList);

        refreshUi();
    }

    private Button smallBtn(String text, boolean primary, View.OnClickListener click) {
        Button b = Ui.button(this, text, primary, click);
        b.setTextSize(12);
        b.setMinHeight(Ui.dp(this, 40));
        b.setMinimumHeight(Ui.dp(this, 40));
        b.setPadding(Ui.dp(this, 6), 0, Ui.dp(this, 6), 0);
        return b;
    }

    private void newDoc() {
        curDoc = store.create(null);
        docs.add(0, curDoc);
        store.saveAll(docs);
        activePage = -1;
        refreshUi();
    }

    private void openCamera() {
        if (checkSelfPermission(Manifest.permission.CAMERA) != PackageManager.PERMISSION_GRANTED) {
            requestPermissions(new String[]{Manifest.permission.CAMERA}, REQ_CAM);
            return;
        }
        camView.setVisibility(View.VISIBLE);
        camPanel.setVisibility(View.VISIBLE);
        overlay.setVisibility(View.GONE);
        editPanel.setVisibility(View.GONE);
        camView.setSurfaceTextureListener(new TextureView.SurfaceTextureListener() {
            @Override public void onSurfaceTextureAvailable(SurfaceTexture st, int w, int h) { startCam(st); }
            @Override public void onSurfaceTextureSizeChanged(SurfaceTexture st, int w, int h) {}
            @Override public boolean onSurfaceTextureDestroyed(SurfaceTexture st) { closeCamera(); return true; }
            @Override public void onSurfaceTextureUpdated(SurfaceTexture st) {}
        });
        if (camView.isAvailable()) startCam(camView.getSurfaceTexture());
    }

    private void startCam(SurfaceTexture st) {
        try {
            closeCameraOnly();
            cam = Camera.open();
            cam.setDisplayOrientation(90);
            Camera.Parameters p = cam.getParameters();
            if (p.getSupportedFocusModes().contains(Camera.Parameters.FOCUS_MODE_CONTINUOUS_PICTURE))
                p.setFocusMode(Camera.Parameters.FOCUS_MODE_CONTINUOUS_PICTURE);
            cam.setParameters(p);
            cam.setPreviewTexture(st);
            cam.startPreview();
        } catch (Exception ex) {
            statusTxt.setText("Kamera gagal dibuka: " + ex.getMessage());
            closeCamera();
        }
    }

    private void snapCamera() {
        if (cam == null) return;
        cam.takePicture(null, null, (data, c) -> {
            closeCamera();
            Bitmap bmp = BitmapFactory.decodeByteArray(data, 0, data.length);
            if (bmp != null) {
                Bitmap rot = DocMath.rotate90(bmp);
                bmp.recycle();
                loadForEdit(rot);
            }
        });
    }

    private void closeCameraOnly() {
        if (cam != null) {
            try { cam.stopPreview(); } catch (Exception ignored) {}
            try { cam.release(); } catch (Exception ignored) {}
            cam = null;
        }
    }

    private void closeCamera() {
        closeCameraOnly();
        camView.setVisibility(View.GONE);
        camPanel.setVisibility(View.GONE);
    }

    private void pickGallery() {
        Intent i = new Intent(Intent.ACTION_OPEN_DOCUMENT);
        i.addCategory(Intent.CATEGORY_OPENABLE);
        i.setType("image/*");
        startActivityForResult(i, REQ_PICK);
    }

    @Override
    public void onRequestPermissionsResult(int req, String[] p, int[] r) {
        if (req == REQ_CAM && r.length > 0 && r[0] == PackageManager.PERMISSION_GRANTED) openCamera();
    }

    @Override
    protected void onActivityResult(int req, int res, Intent data) {
        super.onActivityResult(req, res, data);
        if (req == REQ_PICK && res == RESULT_OK && data != null && data.getData() != null) {
            try (InputStream is = getContentResolver().openInputStream(data.getData())) {
                Bitmap bmp = BitmapFactory.decodeStream(is);
                if (bmp != null) loadForEdit(bmp);
            } catch (Exception ex) {
                statusTxt.setText("Gagal membuka gambar: " + ex.getMessage());
            }
        }
    }

    private void loadForEdit(Bitmap bmp) {
        if (rawBmp != null && rawBmp != bmp) rawBmp.recycle();
        rawBmp = bmp;
        workBmp = bmp.copy(Bitmap.Config.ARGB_8888, false);
        previewImg.setImageBitmap(workBmp);
        editPanel.setVisibility(View.VISIBLE);
        overlay.setVisibility(View.VISIBLE);
        autoDetect();
    }

    private void autoDetect() {
        if (rawBmp == null) return;
        int w = Math.min(240, rawBmp.getWidth());
        int h = Math.max(32, (int) Math.round(rawBmp.getHeight() * (w / (double) rawBmp.getWidth())));
        Bitmap small = Bitmap.createScaledBitmap(rawBmp, w, h, true);
        int[] px = new int[w * h];
        small.getPixels(px, 0, w, 0, 0, w, h);
        small.recycle();
        overlay.setCorners(DocMath.detectCorners(px, w, h));
        statusTxt.setText("Geser 4 sudut lalu ketuk Potong.");
    }

    private void applyCrop() {
        if (rawBmp == null) return;
        Bitmap warped = DocMath.warpPerspective(rawBmp, overlay.getCorners());
        rawBmp.recycle();
        rawBmp = warped;
        overlay.setVisibility(View.GONE);
        applyFilter(filterMode);
    }

    private void rotateWork() {
        if (rawBmp == null) return;
        Bitmap rot = DocMath.rotate90(rawBmp);
        rawBmp.recycle();
        rawBmp = rot;
        applyFilter(filterMode);
    }

    private void applyFilter(int mode) {
        if (rawBmp == null) return;
        filterMode = mode;
        Bitmap f = DocMath.applyFilter(rawBmp, mode);
        if (workBmp != null && workBmp != rawBmp) workBmp.recycle();
        workBmp = f;
        previewImg.setImageBitmap(workBmp);
    }

    private void saveCurrentPage() {
        if (workBmp == null) return;
        try {
            store.addPage(curDoc, workBmp);
            store.saveAll(docs);
            activePage = curDoc.pages.size() - 1;
            statusTxt.setText("Halaman disimpan (" + curDoc.pages.size() + " hal).");
            editPanel.setVisibility(View.GONE);
            overlay.setVisibility(View.GONE);
            refreshUi();
        } catch (Exception ex) {
            statusTxt.setText("Gagal menyimpan halaman: " + ex.getMessage());
        }
    }

    private void exportPdf(boolean sendPc) {
        if (curDoc.pages.isEmpty()) { toast("Belum ada halaman di dokumen ini."); return; }
        statusTxt.setText(sendPc ? "Mengirim PDF ke PC…" : "Menyimpan PDF…");
        new Thread(() -> {
            try {
                File pdf = store.buildPdfFile(curDoc);
                byte[] bytes = DocStore.readAll(pdf);
                String msg = sendPc
                        ? store.sendToPc(bytes, pdf.getName())
                        : "PDF tersimpan: " + store.saveToDownloads(this, bytes, pdf.getName(), "application/pdf");
                runOnUiThread(() -> { statusTxt.setText(msg); toast(msg); });
            } catch (Exception ex) {
                runOnUiThread(() -> statusTxt.setText("Gagal: " + ex.getMessage()));
            }
        }).start();
    }

    private void exportJpg() {
        if (curDoc.pages.isEmpty()) { toast("Belum ada halaman."); return; }
        int idx = activePage >= 0 && activePage < curDoc.pages.size() ? activePage : 0;
        try {
            File f = store.pageFile(curDoc.pages.get(idx));
            byte[] bytes = DocStore.readAll(f);
            String name = DocStore.safeName(curDoc.title) + "_p" + (idx + 1) + ".jpg";
            String msg = "JPG tersimpan: " + store.saveToDownloads(this, bytes, name, "image/jpeg");
            statusTxt.setText(msg);
            toast(msg);
        } catch (Exception ex) {
            statusTxt.setText("Gagal simpan JPG: " + ex.getMessage());
        }
    }

    private void sharePdf() {
        if (curDoc.pages.isEmpty()) { toast("Belum ada halaman."); return; }
        new Thread(() -> {
            try {
                File pdf = store.buildPdfFile(curDoc);
                byte[] bytes = DocStore.readAll(pdf);
                Uri shareUri = null;
                if (Build.VERSION.SDK_INT >= 29) {
                    ContentValues cv = new ContentValues();
                    cv.put(MediaStore.Downloads.DISPLAY_NAME, pdf.getName());
                    cv.put(MediaStore.Downloads.MIME_TYPE, "application/pdf");
                    cv.put(MediaStore.Downloads.RELATIVE_PATH, Environment.DIRECTORY_DOWNLOADS + "/ZaxLet");
                    shareUri = getContentResolver().insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, cv);
                    if (shareUri != null) try (OutputStream os = getContentResolver().openOutputStream(shareUri)) { os.write(bytes); }
                }
                final Uri u = shareUri;
                runOnUiThread(() -> {
                    if (u == null) { toast("Bagikan butuh Android 10+; simpan PDF terlebih dahulu."); return; }
                    Intent s = new Intent(Intent.ACTION_SEND);
                    s.setType("application/pdf");
                    s.putExtra(Intent.EXTRA_STREAM, u);
                    s.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
                    startActivity(Intent.createChooser(s, "Bagikan PDF"));
                });
            } catch (Exception ex) {
                runOnUiThread(() -> statusTxt.setText("Gagal berbagi: " + ex.getMessage()));
            }
        }).start();
    }

    private void runOcr() {
        Bitmap target = workBmp;
        if (target == null && !curDoc.pages.isEmpty()) {
            int idx = activePage >= 0 && activePage < curDoc.pages.size() ? activePage : 0;
            target = BitmapFactory.decodeFile(store.pageFile(curDoc.pages.get(idx)).getAbsolutePath());
        }
        if (target == null) { toast("Ambil atau pilih halaman terlebih dahulu."); return; }
        final Bitmap bmp = target;
        statusTxt.setText("Mengirim ke Windows OCR di PC…");
        new Thread(() -> {
            try {
                String txt = store.ocrViaPc(bmp);
                runOnUiThread(() -> {
                    statusTxt.setText(txt.isEmpty() ? "Tidak ada teks terbaca." : "OCR selesai.");
                    new AlertDialog.Builder(this)
                            .setTitle("Hasil OCR (Windows PC)")
                            .setMessage(txt.isEmpty() ? "(kosong)" : txt)
                            .setPositiveButton("Salin", (d, w) -> {
                                ((ClipboardManager) getSystemService(CLIPBOARD_SERVICE)).setPrimaryClip(ClipData.newPlainText("ocr", txt));
                                toast("Teks OCR disalin.");
                            })
                            .setNegativeButton("Tutup", null)
                            .show();
                });
            } catch (Exception ex) {
                runOnUiThread(() -> statusTxt.setText(ex.getMessage()));
            }
        }).start();
    }

    private void refreshUi() {
        docTitleTxt.setText(curDoc.title + " (" + curDoc.pages.size() + " hal)");
        pageInfoTxt.setText(curDoc.pages.isEmpty() ? "Belum ada halaman." : "Ketuk halaman untuk pratinjau, atau geser urutan:");
        pagesRow.removeAllViews();
        for (int i = 0; i < curDoc.pages.size(); i++) {
            final int idx = i;
            LinearLayout row = new LinearLayout(this);
            row.setGravity(Gravity.CENTER_VERTICAL);
            TextView tv = Ui.text(this, "Halaman " + (i + 1), 13, idx == activePage ? Ui.ACC : Ui.TEXT, true);
            tv.setOnClickListener(v -> {
                activePage = idx;
                Bitmap b = BitmapFactory.decodeFile(store.pageFile(curDoc.pages.get(idx)).getAbsolutePath());
                if (b != null) previewImg.setImageBitmap(b);
                refreshUi();
            });
            row.addView(tv, new LinearLayout.LayoutParams(0, -2, 1f));
            if (i > 0) row.addView(miniAct("↑", v -> {
                String p = curDoc.pages.remove(idx);
                curDoc.pages.add(idx - 1, p);
                store.saveAll(docs);
                refreshUi();
            }));
            if (i < curDoc.pages.size() - 1) row.addView(miniAct("↓", v -> {
                String p = curDoc.pages.remove(idx);
                curDoc.pages.add(idx + 1, p);
                store.saveAll(docs);
                refreshUi();
            }));
            row.addView(miniAct("Hapus", v -> {
                store.pageFile(curDoc.pages.remove(idx)).delete();
                store.saveAll(docs);
                refreshUi();
            }));
            pagesRow.addView(row);
        }

        docsList.removeAllViews();
        for (DocStore.Doc d : docs) {
            LinearLayout row = new LinearLayout(this);
            row.setGravity(Gravity.CENTER_VERTICAL);
            TextView tv = Ui.text(this, d.title + " · " + d.pages.size() + " hal", 13, d == curDoc ? Ui.ACC : Ui.TEXT, d == curDoc);
            tv.setOnClickListener(v -> { curDoc = d; activePage = 0; refreshUi(); });
            row.addView(tv, new LinearLayout.LayoutParams(0, -2, 1f));
            row.addView(miniAct("Ubah", v -> renameDoc(d)));
            if (docs.size() > 1) row.addView(miniAct("Hapus", v -> {
                store.deleteDocFiles(d);
                docs.remove(d);
                if (curDoc == d) curDoc = docs.get(0);
                store.saveAll(docs);
                refreshUi();
            }));
            docsList.addView(row);
        }
    }

    private TextView miniAct(String label, View.OnClickListener click) {
        TextView tv = Ui.text(this, label, 12, Ui.ACC, true);
        tv.setPadding(Ui.dp(this, 8), Ui.dp(this, 6), Ui.dp(this, 8), Ui.dp(this, 6));
        tv.setOnClickListener(click);
        return tv;
    }

    private void renameDoc(DocStore.Doc d) {
        EditText et = Ui.field(this, "Nama dokumen", 1);
        et.setText(d.title);
        new AlertDialog.Builder(this)
                .setTitle("Ganti nama dokumen")
                .setView(et)
                .setPositiveButton("Simpan", (dlg, w) -> {
                    String s = et.getText().toString().trim();
                    if (!s.isEmpty()) { d.title = s; store.saveAll(docs); refreshUi(); }
                })
                .setNegativeButton("Batal", null)
                .show();
    }

    private void toast(String s) { Toast.makeText(this, s, Toast.LENGTH_SHORT).show(); }

    @Override
    protected void onPause() {
        super.onPause();
        closeCameraOnly();
    }

    /** Interactive 4-corner perspective crop overlay. */
    private static final class CropOverlay extends View {
        private final float[] c = {0.08f, 0.08f, 0.92f, 0.08f, 0.92f, 0.92f, 0.08f, 0.92f};
        private final Paint line = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint handle = new Paint(Paint.ANTI_ALIAS_FLAG);
        private int drag = -1;

        CropOverlay(android.content.Context ctx) {
            super(ctx);
            line.setColor(Ui.ACC);
            line.setStrokeWidth(4f);
            line.setStyle(Paint.Style.STROKE);
            handle.setColor(Ui.ACC);
            handle.setStyle(Paint.Style.FILL);
        }

        void setCorners(float[] pts) {
            System.arraycopy(pts, 0, c, 0, 8);
            invalidate();
        }

        float[] getCorners() { return c.clone(); }

        @Override
        protected void onDraw(Canvas canvas) {
            int w = getWidth(), h = getHeight();
            if (w <= 0 || h <= 0) return;
            for (int i = 0; i < 4; i++) {
                int j = (i + 1) % 4;
                canvas.drawLine(c[i * 2] * w, c[i * 2 + 1] * h, c[j * 2] * w, c[j * 2 + 1] * h, line);
                canvas.drawCircle(c[i * 2] * w, c[i * 2 + 1] * h, 18f, handle);
            }
        }

        @Override
        public boolean onTouchEvent(MotionEvent e) {
            int w = getWidth(), h = getHeight();
            if (w <= 0 || h <= 0) return false;
            float nx = Math.max(0f, Math.min(1f, e.getX() / w));
            float ny = Math.max(0f, Math.min(1f, e.getY() / h));
            if (e.getAction() == MotionEvent.ACTION_DOWN) {
                float best = 0.08f;
                drag = -1;
                for (int i = 0; i < 4; i++) {
                    float d = (float) Math.hypot(c[i * 2] - nx, c[i * 2 + 1] - ny);
                    if (d < best) { best = d; drag = i; }
                }
                return drag >= 0;
            }
            if (e.getAction() == MotionEvent.ACTION_MOVE && drag >= 0) {
                c[drag * 2] = nx;
                c[drag * 2 + 1] = ny;
                invalidate();
                return true;
            }
            if (e.getAction() == MotionEvent.ACTION_UP) drag = -1;
            return super.onTouchEvent(e);
        }
    }
}
