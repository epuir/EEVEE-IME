package ime.eevee;

import android.content.Context;
import android.media.MediaRecorder;
import android.os.Build;
import android.util.Size;
import android.view.Surface;
import java.io.IOException;

/** The native sheet alone selects optional microphone audio. No audio bytes reach JavaScript. */
final class CameraMovie {
    final CameraFiles output;
    final MediaRecorder codec;
    final Surface surface;
    final Size size;
    final int fps;
    boolean started;

    @SuppressWarnings("deprecation")
    CameraMovie(Context app, Size size, int fps, int turn, boolean audio, Runnable failure) throws IOException {
        this.size=size;
        this.fps=fps;
        output=new CameraFiles(app,"mp4");
        MediaRecorder recorder=null;
        try {
            recorder=Build.VERSION.SDK_INT>=31 ? new MediaRecorder(app) : new MediaRecorder();
            if(audio)recorder.setAudioSource(MediaRecorder.AudioSource.CAMCORDER);
            recorder.setVideoSource(MediaRecorder.VideoSource.SURFACE);
            recorder.setOutputFormat(MediaRecorder.OutputFormat.MPEG_4);
            if(audio) {
                recorder.setAudioEncoder(MediaRecorder.AudioEncoder.AAC);
                recorder.setAudioSamplingRate(48000);
                recorder.setAudioEncodingBitRate(128000);
                recorder.setAudioChannels(1);
            }
            recorder.setVideoEncoder(CameraSpecs.area(size)>3840L*2160 ?
                    MediaRecorder.VideoEncoder.HEVC : MediaRecorder.VideoEncoder.H264);
            recorder.setVideoSize(size.getWidth(),size.getHeight());
            recorder.setVideoFrameRate(fps);
            recorder.setVideoEncodingBitRate((int)Math.max(1000000L,Math.min(240000000L,
                    CameraSpecs.area(size)*fps/6)));
            recorder.setOrientationHint(turn);
            recorder.setOutputFile(output.descriptor.getFileDescriptor());
            recorder.setOnErrorListener((r,what,extra)->failure.run());
            recorder.prepare();
            surface=recorder.getSurface();
            codec=recorder;
        } catch (RuntimeException | IOException bad) {
            if(recorder!=null)recorder.release();
            output.close();
            throw bad;
        }
    }

    void start() { codec.start(); started=true; }

    boolean finish(boolean save) {
        try {
            if(started)codec.stop();
            if(started && save)output.publish();
            return started && save;
        } catch (IOException | RuntimeException bad) { return false; }
        finally {
            try { codec.release(); } catch(RuntimeException ignored) { }
            surface.release();
            output.close();
        }
    }
}
