package com.zaxlet.hp;

import android.app.Activity;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Color;
import android.graphics.Matrix;
import android.graphics.drawable.Drawable;
import android.media.AudioAttributes;
import android.media.AudioFormat;
import android.media.AudioTrack;
import android.os.Bundle;
import android.view.MotionEvent;
import android.view.View;
import android.widget.Button;
import android.widget.EditText;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.Switch;
import android.widget.TextView;
import org.json.JSONObject;

/** Displays PC screen (/pc/scr/ws), plays PC audio (/pc/aud/ws), and optionally sends touch/text control to PC. */
public final class RemotePcActivity extends Activity {
    private ImageView img;
    private TextView status;
    private volatile boolean stopping;
    private volatile boolean allowControl;
    private Ws scrWs, audWs;
    private AudioTrack track;

    @Override
    protected void onCreate(Bundle b) {
        super.onCreate(b);
        getWindow().setStatusBarColor(Ui.BG);
        LinearLayout root = Ui.page(this, "Layar & Audio PC");
        LinearLayout c = Ui.card(root, "Tampilan PC");
        status = Ui.text(this, "Menyambungkan…", 12, Ui.DIM, false);
        c.addView(status);

        img = new ImageView(this);
        img.setBackgroundColor(Color.BLACK);
        img.setScaleType(ImageView.ScaleType.FIT_CENTER);
        LinearLayout.LayoutParams ilp = new LinearLayout.LayoutParams(-1, Ui.dp(this, 260));
        ilp.topMargin = Ui.dp(this, 8);
        c.addView(img, ilp);

        img.setOnTouchListener((v, e) -> {
            if (!allowControl || scrWs == null || v.getWidth() <= 0 || v.getHeight() <= 0) return false;
            if (e.getAction() == MotionEvent.ACTION_UP) {
                Drawable d = img.getDrawable();
                if (d == null || d.getIntrinsicWidth() <= 0 || d.getIntrinsicHeight() <= 0) return true;
                float[] pts = new float[] { e.getX() - v.getPaddingLeft(), e.getY() - v.getPaddingTop() };
                Matrix inv = new Matrix();
                if (!img.getImageMatrix().invert(inv)) return true;
                inv.mapPoints(pts);
                float dw = d.getIntrinsicWidth();
                float dh = d.getIntrinsicHeight();
                if (pts[0] < 0f || pts[0] > dw || pts[1] < 0f || pts[1] > dh) return true;
                float nx = Math.max(0f, Math.min(1f, pts[0] / dw));
                float ny = Math.max(0f, Math.min(1f, pts[1] / dh));
                sendJson("{\"t\":\"tap\",\"x\":" + nx + ",\"y\":" + ny + "}");
            }
            return true;
        });

        Switch ctrlSw = new Switch(this);
        ctrlSw.setText("Kirim sentuhan & ketikan ke PC (harus diizinkan di PC)");
        ctrlSw.setTextColor(Ui.TEXT);
        ctrlSw.setTextSize(13);
        ctrlSw.setChecked(false);
        ctrlSw.setOnCheckedChangeListener((btn, on) -> allowControl = on);
        c.addView(ctrlSw, Ui.gap(this, 8));

        LinearLayout keyRow = new LinearLayout(this);
        EditText input = Ui.field(this, "Ketik teks ke PC", 1);
        keyRow.addView(input, new LinearLayout.LayoutParams(0, Ui.dp(this, 44), 1f));
        Button sendBtn = Ui.button(this, "Kirim", true, v -> {
            String txt = input.getText().toString();
            if (!allowControl || txt.isEmpty()) return;
            try {
                sendJson(new JSONObject().put("t", "text").put("s", txt).toString());
                input.setText("");
            } catch (Exception ignored) {}
        });
        keyRow.addView(sendBtn, new LinearLayout.LayoutParams(-2, -2));
        c.addView(keyRow, Ui.gap(this, 8));

        c.addView(Ui.button(this, "Putus", false, v -> finish()), Ui.gap(this, 8));
        startStreams();
    }

    private void sendJson(String json) {
        Ws w = scrWs;
        if (w == null) return;
        new Thread(() -> { try { w.sendText(json); } catch (Exception ignored) {} }).start();
    }

    private void startStreams() {
        new Thread(() -> {
            try {
                scrWs = new Ws("/pc/scr/ws");
                runOnUiThread(() -> status.setText("Tersambung ke layar PC."));
                while (!stopping) {
                    byte[] jpg = scrWs.readBinary();
                    if (jpg == null) break;
                    if (jpg.length == 0) continue;
                    Bitmap bmp = BitmapFactory.decodeByteArray(jpg, 0, jpg.length);
                    if (bmp != null) runOnUiThread(() -> img.setImageBitmap(bmp));
                }
            } catch (Exception ex) {
                if (!stopping) runOnUiThread(() -> status.setText("Layar PC terputus: " + ex.getMessage()));
            }
        }, "zaxlet-pc-scr").start();

        new Thread(() -> {
            try {
                audWs = new Ws("/pc/aud/ws");
                int minBuf = AudioTrack.getMinBufferSize(48000, AudioFormat.CHANNEL_OUT_MONO, AudioFormat.ENCODING_PCM_16BIT);
                track = new AudioTrack.Builder()
                        .setAudioAttributes(new AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_MUSIC).build())
                        .setAudioFormat(new AudioFormat.Builder().setEncoding(AudioFormat.ENCODING_PCM_16BIT).setSampleRate(48000).setChannelMask(AudioFormat.CHANNEL_OUT_MONO).build())
                        .setBufferSizeInBytes(Math.max(minBuf, 8192))
                        .setTransferMode(AudioTrack.MODE_STREAM)
                        .build();
                track.play();
                while (!stopping) {
                    byte[] pcm = audWs.readBinary();
                    if (pcm == null) break;
                    if (pcm.length > 0) track.write(pcm, 0, pcm.length);
                }
            } catch (Exception ignored) {}
        }, "zaxlet-pc-aud").start();
    }

    @Override
    protected void onDestroy() {
        stopping = true;
        if (scrWs != null) scrWs.close();
        if (audWs != null) audWs.close();
        if (track != null) { try { track.stop(); track.release(); } catch (Exception ignored) {} }
        super.onDestroy();
    }
}
