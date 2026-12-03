package com.rexetstudio.refresh;

import android.app.Activity;
import android.view.Display;
import android.view.Window;
import android.view.WindowManager;

public class RefreshRate {
    public static void applyMax(final Activity activity) {
        activity.runOnUiThread(new Runnable() {
            public void run() {
                try {
                    Window window = activity.getWindow();
                    Display display = window.getWindowManager().getDefaultDisplay();
                    Display.Mode[] modes = display.getSupportedModes();
                    Display.Mode best = display.getMode();
                    for (Display.Mode m : modes) {
                        if (m.getRefreshRate() > best.getRefreshRate() + 0.01f) {
                            best = m;
                        }
                    }
                    WindowManager.LayoutParams lp = window.getAttributes();
                    lp.preferredDisplayModeId = best.getModeId();
                    window.setAttributes(lp);
                } catch (Throwable t) {
                }
            }
        });
    }
}
