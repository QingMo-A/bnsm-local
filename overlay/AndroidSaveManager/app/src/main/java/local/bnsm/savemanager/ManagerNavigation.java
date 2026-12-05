package local.bnsm.savemanager;

import android.content.Context;
import android.content.res.ColorStateList;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.view.Gravity;
import android.widget.ImageView;
import android.widget.LinearLayout;
import android.widget.TextView;
import java.util.function.Consumer;

final class ManagerNavigation extends LinearLayout {
    private static final String[] PAGES={"saves","backups","mods","bots","more"};
    private static final String[] LABELS={"存档","备份","模组","人机","更多"};
    private static final int[] ICONS={
        R.drawable.nav_saves,R.drawable.nav_backups,R.drawable.nav_mods,R.drawable.nav_bots,R.drawable.nav_more
    };
    private static final int ACTIVE=0xff07585b;
    private static final int INACTIVE=0xff526472;
    private final LinearLayout[] tabs=new LinearLayout[PAGES.length];
    private final ImageView[] icons=new ImageView[PAGES.length];
    private final TextView[] labels=new TextView[PAGES.length];

    ManagerNavigation(Context context,Consumer<String> open) {
        super(context);
        setOrientation(HORIZONTAL);
        setPadding(dp(4),dp(3),dp(4),dp(4));
        setBackgroundColor(0xfffafcfd);
        for(int i=0;i<PAGES.length;i++){
            final String page=PAGES[i];
            LinearLayout item=tabs[i]=new LinearLayout(context);
            item.setOrientation(VERTICAL);
            item.setGravity(Gravity.CENTER);
            item.setMinimumHeight(dp(64));
            item.setPadding(0,dp(4),0,dp(3));
            item.setBackground(new RippleDrawable(ColorStateList.valueOf(0x2007585b),null,pill(0xffffffff)));
            item.setContentDescription(LABELS[i]);
            item.setFocusable(true);
            item.setOnClickListener(view->open.accept(page));

            ImageView icon=icons[i]=new ImageView(context);
            icon.setImageResource(ICONS[i]);
            icon.setScaleType(ImageView.ScaleType.CENTER_INSIDE);
            icon.setPadding(dp(12),dp(4),dp(12),dp(4));
            icon.setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);
            item.addView(icon,new LayoutParams(dp(56),dp(32)));

            TextView label=labels[i]=new TextView(context);
            label.setGravity(Gravity.CENTER);
            label.setText(LABELS[i]);
            label.setTextSize(12);
            label.setImportantForAccessibility(IMPORTANT_FOR_ACCESSIBILITY_NO);
            item.addView(label,new LayoutParams(-1,-2));
            addView(item,new LayoutParams(0,-1,1));
        }
    }

    void showSelection(String page){
        String primary=page.equals("logs")||page.equals("exports")||page.equals("connection")?"more":page;
        for(int i=0;i<PAGES.length;i++){
            boolean selected=PAGES[i].equals(primary);
            tabs[i].setSelected(selected);
            icons[i].setColorFilter(selected?ACTIVE:INACTIVE);
            icons[i].setBackground(selected?pill(0xffd8eeeb):null);
            labels[i].setTextColor(selected?ACTIVE:INACTIVE);
            labels[i].setTypeface(null,selected?Typeface.BOLD:Typeface.NORMAL);
        }
    }

    private int dp(int size){return Math.round(size*getResources().getDisplayMetrics().density);}
    private GradientDrawable pill(int color){
        GradientDrawable shape=new GradientDrawable();
        shape.setColor(color);
        shape.setCornerRadius(dp(16));
        return shape;
    }
}
