package local.bnsm.bridge;

import android.content.Context;
import android.content.SharedPreferences;
import android.util.Log;
import java.io.File;
import java.io.FileInputStream;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import org.json.JSONObject;

final class ConnectionSettings {
    private static final String PREFS = "bnsm_connection";
    private static final String LOCAL = "useLocal", HOST = "host", PORT = "directoryPort";
    private static final String IDENTITY = "identity", PIN = "certificatePin";

    private static SharedPreferences preferences(Context context) {
        return context.getSharedPreferences(PREFS, Context.MODE_PRIVATE);
    }

    private static File path(Context context) { return new File(context.getFilesDir(), "connection.json"); }

    static JSONObject read(Context context) throws Exception {
        SharedPreferences prefs = preferences(context);
        try { return read(path(context), prefs); }
        catch (Exception unreadable) { return legacy(prefs).put("needsRepair", true); }
    }

    static JSONObject forStartup(Context context) {
        try { return read(path(context), preferences(context)); }
        catch (Exception error) {
            Log.e("BnsmLocalHost", "Cannot read saved server settings; using previous preferences", error);
            try { return legacy(preferences(context)); }
            catch (Exception ignored) { return new JSONObject(); }
        }
    }

    private static JSONObject legacy(SharedPreferences prefs) throws Exception {
        return new JSONObject().put(LOCAL, prefs.getBoolean(LOCAL, true))
            .put(HOST, prefs.getString(HOST, "")).put(PORT, prefs.getInt(PORT, 10101));
    }

    static JSONObject read(File config, SharedPreferences prefs) throws Exception {
        if (!config.exists()) return legacy(prefs);
        byte[] bytes = new byte[1024];
        try (FileInputStream stream = new FileInputStream(config)) {
            int size = 0, count;
            while (size < bytes.length && (count = stream.read(bytes, size, bytes.length - size)) > 0) size += count;
            if (stream.read() != -1) throw new IOException("服务器连接文件过大。");
            JSONObject settings = new JSONObject(new String(bytes, 0, size, StandardCharsets.UTF_8));
            boolean local = settings.getBoolean(LOCAL);
            String host = settings.getString(HOST);
            int port = settings.getInt(PORT);
            if (!local && (!validHost(host) || port < 1 || port > 65535))
                throw new IOException("已保存的服务器地址或端口无效。");
            return settings;
        }
    }

    static JSONObject save(Context context, String argument) throws Exception {
        return save(path(context), preferences(context), argument);
    }

    static synchronized JSONObject save(File config, SharedPreferences prefs, String argument) throws Exception {
        if (argument == null || argument.length() > 1024) throw new IOException("服务器设置格式无效。");
        JSONObject update = new JSONObject(argument);
        Object mode = update.opt(LOCAL);
        if (!(mode instanceof Boolean)) throw new IOException("请选择本地或外部服务端。");
        boolean useLocal = (boolean)mode;
        JSONObject settings;
        if (useLocal) {
            try { settings = read(config, prefs); }
            catch (Exception unreadable) { settings = legacy(prefs); }
        } else {
            settings = new JSONObject();
        }
        if (!useLocal) {
            String host = update.getString(HOST).trim();
            if (!validHost(host)) throw new IOException("请输入有效的 IPv4 地址或域名。");
            Object port = update.opt(PORT);
            if (!(port instanceof Integer) || (int)port < 1 || (int)port > 65535)
                throw new IOException("目录服端口范围为 1–65535。");
            settings.put(HOST, host).put(PORT, port);
            String identity = update.optString(IDENTITY, "").trim();
            String pin = update.optString(PIN, "").trim();
            if (!identity.isEmpty() || !pin.isEmpty()) {
                if (!identity.matches("[A-Za-z0-9_.@-]{1,128}:[A-Fa-f0-9]{64}") || !pin.matches("[A-Fa-f0-9]{64}"))
                    throw new IOException("请填写完整的连接凭据和 64 位证书指纹。");
                settings.put(IDENTITY, identity).put(PIN, pin);
            }
        }
        settings.put(LOCAL, useLocal);
        SharedWorkspace.atomic(config, settings.toString());
        return settings;
    }

    private static boolean validHost(String host) {
        if (host.length() > 253) return false;
        if (host.matches("[0-9.]+")) {
            String[] parts = host.split("\\.", -1);
            if (parts.length != 4) return false;
            for (String part : parts)
                if (!part.matches("0|[1-9][0-9]{0,2}") || Integer.parseInt(part) > 255) return false;
            return true;
        }
        return host.matches("(?i)[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?(?:\\.[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?)*\\.?");
    }

    private ConnectionSettings() {}
}
