package ime.eevee;

import android.app.Activity;
import android.app.Instrumentation;
import android.os.Bundle;
import java.io.File;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;

/** Offline checks; do not contact any AI service or change the user's IME. */
public final class DeviceChecks extends Instrumentation {
    private boolean shareUi;
    private boolean grayUi;
    private boolean creativeUi;
    private boolean windowsUi;
    private boolean apkFixtures;
    private boolean stickersOnly;
    private boolean typingOnly;
    private boolean launcherOnly;
    private boolean miniWidgetHost;
    private boolean widgetInputs;
    private String cameraDemo, studioTest;
    @Override public void onCreate(Bundle args) {
        super.onCreate(args);
        shareUi = args != null && "true".equals(args.getString("webUi"));
        grayUi = args != null && "true".equals(args.getString("grayUi"));
        creativeUi = args != null && "true".equals(args.getString("creativeUi"));
        windowsUi = args != null && "true".equals(args.getString("windowsUi"));
        apkFixtures = args != null && "true".equals(args.getString("apkFixtures"));
        stickersOnly = args != null && "true".equals(args.getString("stickersOnly"));
        typingOnly = args != null && "true".equals(args.getString("typingOnly"));
        launcherOnly = args != null && "true".equals(args.getString("launcherOnly"));
        miniWidgetHost = args != null && "true".equals(args.getString("miniWidgetHost"));
        studioTest = args == null ? null : args.getString("studioTest");
        cameraDemo = args==null ? null : args.getString("cameraDemo");
        widgetInputs = args != null && "true".equals(args.getString("widgetInputs"));
        start();
    }

    @Override public void onStart() {
        Bundle report = new Bundle();
        try {
            if ("large71".equals(studioTest)) {
                report.putString("stream",PerformanceChecks.large(this));
                finish(Activity.RESULT_OK,report);
                return;
            }
            if ("graphics72".equals(studioTest) || "scenes72".equals(studioTest)) {
                report.putString("stream",GraphicsChecks.run(this, "scenes72".equals(studioTest)));
                finish(Activity.RESULT_OK,report);
                return;
            }
            if ("vulkan72".equals(studioTest)) {
                report.putString("stream",VulkanChecks.run(this));
                finish(Activity.RESULT_OK,report);
                return;
            }
            if ("shelfSpeed".equals(studioTest)) {
                report.putString("stream",LibrarySpeedChecks.run(this));
                finish(Activity.RESULT_OK,report);
                return;
            }
            if ("desktopSpeed".equals(studioTest) || "desktopLayers".equals(studioTest)) {
                report.putString("stream",DesktopSpeedChecks.run(this,"desktopLayers".equals(studioTest)));
                finish(Activity.RESULT_OK,report);
                return;
            }
            if ("jobs71".equals(studioTest)) {
                new GenerationQueueChecks(this).managedTrials();
                report.putString("stream","PASS concurrent trial queue, complete after exit, original read/opt-out and deletion");
                finish(Activity.RESULT_OK,report);
                return;
            }
            if ("perf71".equals(studioTest)) {
                report.putString("stream",PerformanceChecks.run(this));
                finish(Activity.RESULT_OK,report);
                return;
            }
            if ("draftSpeed".equals(studioTest)) {
                report.putString("stream",SpeedChecks.checkpoint(getTargetContext()));
                finish(Activity.RESULT_OK,report);
                return;
            }
            if ("examples71".equals(studioTest)) {
                report.putString("stream",TrialChecks.corpus(this));
                finish(Activity.RESULT_OK,report);
                return;
            }
            if ("trialEdge".equals(studioTest)) {
                report.putString("stream",TrialChecks.interruptions(this));
                finish(Activity.RESULT_OK,report);
                return;
            }
            if ("trial".equals(studioTest)) {
                report.putString("stream",TrialChecks.run(this));
                finish(Activity.RESULT_OK,report);
                return;
            }
            if ("desktop71".equals(studioTest)) {
                DesktopEngineChecks.run();
                DesktopGestureChecks.run(this);
                report.putString("stream",DesktopEngineChecks.ui(this,false));
                finish(Activity.RESULT_OK,report);
                return;
            }
            if ("speed".equals(studioTest)) {
                report.putString("stream",SpeedChecks.run(this));
                finish(Activity.RESULT_OK,report);
                return;
            }
            if ("checkpoint".equals(studioTest) || "resume".equals(studioTest)) {
                ProjectEngineChecks.acrossRestart(getTargetContext(),"resume".equals(studioTest));
                report.putString("stream","PASS: process restart test " + studioTest);
                finish(Activity.RESULT_OK,report);
                return;
            }
            if ("project".equals(studioTest)) {
                ProjectFilesChecks.run();
                ProjectEngineChecks.run(getTargetContext());
                CodeViewChecks.run(this);
                report.putString("stream","PASS: multi-file WebView, deltas, resume, scope, smart context, syntax preflight, repair, cancel");
                finish(Activity.RESULT_OK,report);
                return;
            }
            if ("engine".equals(studioTest)) {
                AioaResponseChecks.run();
                AioaWaitChecks.run();
                TransportChecks.run();
                AioaIntegrationChecks.run(getTargetContext());
                ProjectFilesChecks.run();
                ProjectEngineChecks.run(getTargetContext());
                report.putString("stream","PASS: providers, streaming, project files, incremental edits");
                finish(Activity.RESULT_OK,report);
                return;
            }
            if ("aioa".equals(studioTest)) {
                AioaResponseChecks.run();
                AioaWaitChecks.run();
                TransportChecks.run();
                AioaIntegrationChecks.run(getTargetContext());
                report.putString("stream","PASS: AIOA long streams, idle/total limits, receipts, recovery and cancellation");
                finish(Activity.RESULT_OK,report);
                return;
            }
            if ("speech".equals(studioTest)) {
                SpeechChecks.run(this);
                report.putString("stream","PASS: offline VITS, AudioTrack, queue, pause, cancel, isolation, JS automation, routes");
                finish(Activity.RESULT_OK,report);
                return;
            }
            if ("automations".equals(studioTest)) {
                AutomationJsChecks.run();
                AutomationChecks.run(this);
                WorkTileChecks.run(getTargetContext());
                MiniServiceChecks.parallel(this);
                report.putString("stream","PASS: QuickJS, event/action validation, examples, concurrent tasks, isolation, tiles, legacy reminders");
                finish(Activity.RESULT_OK,report);
                return;
            }
            if ("system".equals(studioTest)) {
                SystemAdjustChecks.run(getTargetContext());
                SystemToolsChecks.run(getTargetContext());
                SystemIntegrationChecks.run(getTargetContext());
                WorkTileChecks.run(getTargetContext());
                SystemIntegrationChecks.bridge(this);
                SystemAdjustChecks.device(getTargetContext());
                SystemToolsChecks.device(getTargetContext());
                report.putString("stream","PASS: system changes, automatic zen rule, restoration, usage, alarms, IR and tile isolation");
                finish(Activity.RESULT_OK,report);
                return;
            }
            if ("links".equals(studioTest)) {
                LinkChecks.run(getTargetContext());
                LinkChecks.player(this);
                LinkChecks.signals(this);
                CodeViewChecks.run(this);
                report.putString("stream","PASS: device links, active media session, transport, notification isolation, revocation and guest WebView");
                finish(Activity.RESULT_OK,report);
                return;
            }
            if ("audio".equals(studioTest)) {
                StudioMixerChecks.run();
                StudioMediaChecks.run(getTargetContext());
                StudioTransportChecks.run(this);
                report.putString("stream", "PASS: studio PCM, playback, pause, WAV and private samples");
                finish(Activity.RESULT_OK, report);
                return;
            }
            if ("album".equals(cameraDemo)) {
                CameraAlbumChecks.run(getTargetContext());
                report.putString("stream","PASS: gallery output, legacy photos, pixels and invalid input");
                finish(Activity.RESULT_OK,report);
                return;
            }
            if ("demo".equals(studioTest) || "native".equals(cameraDemo) || "legacy".equals(cameraDemo)) {
                // Explicit, interactive smoke test. No hardware is opened until the tester selects a lens.
                String demo = "demo".equals(studioTest) ? "studio" : "native".equals(cameraDemo) ? "native-camera" : "prism";
                Activity ui=startActivitySync(new android.content.Intent(getTargetContext(),CodeRunActivity.class)
                        .addFlags(android.content.Intent.FLAG_ACTIVITY_NEW_TASK)
                        .putExtra("preview",CodeBook.example(getTargetContext(),demo)));
                for(int i=0;i<360 && !ui.isFinishing() && !ui.isDestroyed();i++)
                    android.os.SystemClock.sleep(500);
                runOnMainSync(ui::finish);
                report.putString("stream","Closed "+demo);
                finish(Activity.RESULT_OK,report);
                return;
            }
            if (widgetInputs) {
                HomeLayoutChecks.interactive(this);
                report.putString("stream","PASS: isolated widget, tilt, rhythm, sound and synthetic cameras");
                finish(Activity.RESULT_OK,report);
                return;
            }
            if (launcherOnly) {
                LauncherGridChecks.run();
                LauncherSearchChecks.run();
                HomeLayoutChecks.run(this,miniWidgetHost);
                DesktopGestureChecks.run(this);
                HomeWidgetPickerChecks.run(this);
                report.putString("stream", "PASS: launcher placement, search, widget picker, layout and gestures"
                        + (miniWidgetHost ? ", hosted MiniWidget" : ""));
                finish(Activity.RESULT_OK, report);
                return;
            }
            if (apkFixtures) {
                ApkExportChecks.run(this, true);
                report.putString("stream", "PASS: standalone APK fixtures");
                finish(Activity.RESULT_OK, report);
                return;
            }
            StickerChecks.run(getTargetContext());
            StickerArtChecks.run(getTargetContext());
            StickerStoreChecks.run(getTargetContext());
            StickerDeliveryChecks.run(getTargetContext());
            if (stickersOnly) {
                KeyboardChecks.run(getTargetContext());
                runOnMainSync(() -> KeyboardChecks.checkInsets(getTargetContext()));
                report.putString("stream", "PASS: pinyin, sticker topics, captions, artwork, providers, offline library and delivery");
                finish(Activity.RESULT_OK, report);
                return;
            }
            TypingMemoryChecks.run(getTargetContext());
            ChatLexiconChecks.run(getTargetContext());
            KeyGestureChecks.run(getTargetContext());
            TypingSessionChecks.run(getTargetContext());
            PersonaChecks.run(getTargetContext());
            runOnMainSync(() -> ToolbarChecks.run(getTargetContext()));
            if (typingOnly) {
                KeyboardChecks.run(getTargetContext());
                report.putString("stream", "PASS: typing memory, modern words, composition, context, corrections, gestures, privacy, stickers, personas, toolbar and selection");
                finish(Activity.RESULT_OK, report);
                return;
            }
            AppearanceChecks.run();
            GenerationStoreChecks.run(getTargetContext());
            GenerationResultChecks.run(getTargetContext());
            if (grayUi) new GenerationQueueChecks(this).run();
            KeyboardChecks.run(getTargetContext());
            DictationMicChecks.run();
            SenseVoiceChecks.run(this);
            runOnMainSync(() -> KeyboardChecks.checkInsets(getTargetContext()));
            AiChecks.run();
            AioaCatalogChecks.run();
            AioaResponseChecks.run();
            AioaWaitChecks.run();
            TransportChecks.run();
            AioaIntegrationChecks.run(getTargetContext());
            KeyboardReplyChecks.run();
            InputSceneChecks.run();
            SearchSiteChecks.run();
            SearchIntentChecks.run(getTargetContext());
            VisionChecks.run();
            WebSearchChecks.run();
            WebMemoryChecks.run(getTargetContext());
            BrowserRecentChecks.run();
            RecentSitesChecks.run(getTargetContext());
            OwnerMemoryChecks.run(getTargetContext());
            WebDocumentChecks.run(getTargetContext());
            WebFlowChecks.run(getTargetContext());
            if (shareUi) WebFlowChecks.localShare(this);
            CaptureChecks.run(getTargetContext());
            MultiImageRequestChecks.run();
            KeyboardImagesChecks.run();
            ProgramChecks.run();
            EffectFlowChecks.run(getTargetContext());
            CreativeChecks.run(getTargetContext());
            LocalOpenChecks.run(getTargetContext());
            DeviceActionChecks.run(getTargetContext());
            DeviceBridgeChecks.run(getTargetContext());
            ToneRecipeChecks.run();
            ToneSettingsChecks.run(getTargetContext());
            SensorStreamChecks.run(getTargetContext());
            SignalChecks.run(getTargetContext());
            FilterDesignChecks.run(getTargetContext());
            VisualCapabilitiesChecks.run();
            MiniServiceChecks.run();
            ProjectFilesChecks.run();
            ProjectEngineChecks.run(getTargetContext());
            CodeBookChecks.run(getTargetContext());
            MiniExportChecks.run();
            ApkExportChecks.run(this, false);
            RuntimeToolsChecks.run(this);
            RuntimeChecks.routing(getTargetContext());
            SystemAdjustChecks.run(getTargetContext());
            SystemToolsChecks.run(getTargetContext());
            SystemIntegrationChecks.run(getTargetContext());
            WorkTileChecks.run(getTargetContext());
            ExternalPortsChecks.run();
            WorkspacePortChecks.run();
            LinkChecks.run(getTargetContext());
            runOnMainSync(() -> RuntimeLayerChecks.run(getTargetContext()));
            runOnMainSync(() -> DesktopAccessChecks.run(getTargetContext()));
            runOnMainSync(() -> DesktopStackChecks.run(getTargetContext()));
            DesktopEngineChecks.run();
            SynthMixerChecks.run();
            StudioMixerChecks.run();
            StudioMediaChecks.run(getTargetContext());
            LauncherGridChecks.run();
            LauncherSearchChecks.run();
            HomeScanChecks.run(getTargetContext());
            HomeExportChecks.run(getTargetContext());
            HomeCopyChecks.run(getTargetContext());
            HomeMergeChecks.run();
            HomeSyncIconsChecks.run(getTargetContext());
            HomeSyncChecks.run(this);
            BeatSpectrumChecks.run(getTargetContext());
            ProgramAppsChecks.run(getTargetContext());
            WindowChecks.bounds();
            TerminalRouteChecks.run(getTargetContext());
            runOnMainSync(() -> TerminalWorksChecks.run(getTargetContext()));
            CameraControlsChecks.run(getTargetContext());
            CodeCameraChecks.run(getTargetContext(), getContext());
            runOnMainSync(() -> {
                MiniChecks.run(getTargetContext());
                MiniWidgetChecks.run(getTargetContext());
            });
            FilterCompatibilityChecks.run();
            FilterFlowChecks.run();
            if (creativeUi) FilterFlowChecks.ui(this);
            PhotoFilterChecks.run(getTargetContext());
            runOnMainSync(() -> FilterRenderChecks.run(getTargetContext()));
            if (grayUi) EffectFlowChecks.grayPreview(this);
            if (creativeUi) PromptChecks.run(this);
            if (creativeUi) ScreenshotChecks.run(this);
            if (creativeUi) CreativeUiChecks.run(this);
            if (creativeUi) CodeViewChecks.run(this);
            if (creativeUi) MiniExportChecks.web(this);
            if (windowsUi) RuntimeChecks.ui(this);
            if (creativeUi) CreativeSoundChecks.run(this);
            if (creativeUi) DesktopGestureChecks.run(this);
            if (creativeUi) HomeLayoutChecks.run(this);
            if (creativeUi) HomeWidgetPickerChecks.run(this);
            if (windowsUi) SynthPlaybackChecks.run(this);
            String desktop = creativeUi ? DesktopEngineChecks.ui(this, windowsUi) : "";
            String windows = desktop + (windowsUi ? "synth output, mute, multi-window overlays, " + WindowChecks.run(this) + ", " : "");
            TaskChecks.run(getTargetContext());
            runOnMainSync(() -> OverlayChecks.run(getTargetContext()));
            check(false, TaskBook.SCRIPTS[0], TaskBook.INPUTS[0], 0, "3 小林");
            check(true, TaskBook.SCRIPTS[1], TaskBook.INPUTS[1], 0, "平均数 25");
            check(false, "printf 'ok:'; cat; exit 7", "你好", 7, "ok:你好");
            check(false, "for i in 3 1 2; do echo $i; done | sort | head -n 2", "", 0, "1\n2");
            check(false, "help", "", 0, "grep");
            check(false, "echo 'a' | wc -l", "", 0, "1");
            check(false, "sleep 20", "", -1, "已停止运行");
            check(false, "echo ready", "", 0, "ready");
            check(false, "unknown_command_eevee", "", 127, "不支持");
            check(false, "seq 20000", "", 1, "已截断");
            check(false, "if then", "", 2, "shell");
            String pad = new String(new char[32_000]).replace('\0', 'x');
            check(true, "#" + pad + "\nprint(len(input()))", pad, 0, "32000");
            check(false,"#" + pad + "\nwc -c",pad,0,"32000");
            check(true, "import math, sys, json\nprint(math.factorial(5), json.dumps([1]), input())",
                    "伊布", 0, "120 [1] 伊布");
            check(true, "print(1/0)", "", 1, "ZeroDivisionError");
            check(true, "from collections import Counter\nprint(Counter('abcd')['a'])", "", 0, "1");
            check(true, "import csv, zlib, random, statistics, re, unicodedata\n"
                    + "print(statistics.mean([1, 3]), unicodedata.normalize('NFC', input()))",
                    "你好🌿", 0, "2 你好🌿");
            check(true, "print('x' * 33000)", "", 1, "已截断");
            File marker = File.createTempFile("isolation", ".txt", getTargetContext().getFilesDir());
            try {
                check(false, "test -r '" + marker + "' && echo LEAK || echo isolated", "", 0, "isolated");
                check(true, "import os\nprint(os.access('" + marker + "', os.R_OK))", "", 0, "False");
            } finally {
                marker.delete();
            }
            report.putString("stream", "\nPASS: desktop sync, layout merge, icon refresh, ordered mixed gallery and screenshot requests, picker handoff, editor scenes, search terms, SenseVoiceSmall zh/en partials and final, held dictation, text revisions, voice endpoint detection, web search, memories, HTML documents, keyboard handoff, voice routing and privacy, "
                    + "standalone APK signing, upgrade and isolation, mini export, generation journal, draft round trips, " + (grayUi ? "parallel foreground queue, cancel and preview after exit, " : "")
                    + "sensor data, signal permissions, overlay limits, frequency bands, filter recipes, filter rendering, photo filters, "
                    + windows + "synth DSP, program apps, frequency analysis, code generation protocol, program storage, offline face and hand detection, "
                    + (creativeUi ? "system screenshots and masked credentials, HTML, JS, camera pixels, sensor delivery, sensor switch persistence and isolation, Canvas 2D, WebGL, gestures, multiple sensors, same-game fullscreen, worker timeout, wallpaper pixels, app and folder routing, " : "")
                    + (shareUi ? "local share UI, " : "")
                    + "terminal routing, unified library, mini app protocols, interaction, arithmetic, widget rendering and automation triggers, pinyin, passwords, AI protocol, AIOA catalogs, streaming, poll and credential isolation, keyboard reply options, vision requests, screenshot crop, programmable effects, task revisions, overlay rendering, tap isolation, wallpaper, fracture tracking, passive trial window, samples, history, favorites, local ADB routing and limits, shell, Python, isolated files, cancel and restart\n");
            finish(Activity.RESULT_OK, report);
        } catch (Throwable failure) {
            report.putString("stream", "\nFAIL: " + android.util.Log.getStackTraceString(failure) + "\n");
            finish(Activity.RESULT_CANCELED, report);
        }
    }

    private void check(boolean python, String script, String stdin, int status, String expected) throws Exception {
        CountDownLatch finished = new CountDownLatch(1);
        String[] failure = {null};
        runOnMainSync(() -> {
            ScriptRunner worker = new ScriptRunner(getTargetContext(), python, script, stdin, (code, text) -> {
                if (status != code || !text.contains(expected)) {
                    failure[0] = script + " returned " + code + " [" + text + "], expected " + status + " [" + expected + "]";
                }
                finished.countDown();
            });
            worker.start();
            if (status == -1) new android.os.Handler(android.os.Looper.getMainLooper()).postDelayed(worker::cancel, 350);
        });
        if (!finished.await(35, TimeUnit.SECONDS)) throw new AssertionError("No callback");
        if (failure[0] != null) throw new AssertionError(failure[0]);
    }
}
