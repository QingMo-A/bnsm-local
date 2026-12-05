package local.bnsm.bridge;

import org.json.*;
import java.io.*;
import java.util.*;
import java.util.zip.*;

/** Stores declarative manifests and the explicitly supported artwork files. */
final class ContentMods {
    private static final String TOOLS_ID = "qingmo.local-tools";
    private static final String PORTRAIT_EDITOR_ID = "qingmo.portrait-editor";
    private static final String ADVENTURE_MATERIALS_ID = "qingmo.adventure-material-drops";
    private static final int MAX_JSON = 64 * 1024;

    private static JSONObject profile(File state) throws Exception {
        if (!state.exists()) return new JSONObject().put("Version",1).put("Mods",new JSONArray());
        try (InputStream input = new FileInputStream(state)) {
            return parseProfile(read(input));
        }
    }

    private static String read(InputStream input) throws Exception {
        ByteArrayOutputStream bytes = new ByteArrayOutputStream();
        byte[] buffer = new byte[8192];
        int count;
        while ((count=input.read(buffer))!=-1) {
            if (bytes.size()+count>MAX_JSON) throw new IOException("模组清单或配置文件过大。");
            bytes.write(buffer,0,count);
        }
        try {
            String text=SaveArchiveReader.json(bytes.toByteArray());
            JsonDocumentPatch.validateUnique(text);
            return text;
        } catch(Exception error){throw new IOException("模组 JSON 无效或存在重复字段。",error);}
    }

    private static IOException invalid() { return new IOException("模组清单或配置格式无效。"); }

    private static JSONObject parseProfile(String text) throws Exception {
        if (text==null || text.getBytes(java.nio.charset.StandardCharsets.UTF_8).length>MAX_JSON) throw invalid();
        JsonDocumentPatch.validateUnique(text);
        JSONObject profile=new JSONObject(text);
        fields(profile,"Version","Mods");
        integer(profile,"Version",1,1);
        JSONArray mods=profile.getJSONArray("Mods");
        if (mods.length()>32) throw invalid();
        Set<String> ids=new HashSet<>();
        for (int i=0;i<mods.length();i++) {
            JSONObject mod=mods.getJSONObject(i);
            if (!mod.has("Disabled")) mod.put("Disabled",false);
            DataModFormat.fields(mod,new String[]{"Id","Version","Requires","RequiresVersion","Patches","Disabled"},"Data");
            if (!ids.add(mod.getString("Id")) || !(mod.get("Disabled") instanceof Boolean)) throw invalid();
            compatible(mod);
        }
        boolean patched=false;
        boolean dataMod=false;
        for (int i=0;i<mods.length();i++) {
            JSONObject mod=mods.getJSONObject(i);
            if(!mod.getBoolean("Disabled")&&DataModFormat.isData(mod))dataMod=true;
            if (mod.getBoolean("Disabled") || mod.getJSONArray("Patches").length()==0) continue;
            if (patched) throw new IOException("配置中有多个模组修改同一技能。");
            patched=true;
        }
        if(patched&&dataMod)throw new IOException("旧版玩法模组与数据模组不能同时启用，请先停用旧版玩法模组。");
        return profile;
    }

    private static int integer(JSONObject row,String key,int min,int max) throws Exception {
        Object value=row.get(key);
        if (!(value instanceof Integer || value instanceof Long)) throw invalid();
        long number=((Number)value).longValue();
        if (number<min || number>max) throw invalid();
        return (int)number;
    }

    private static void fields(JSONObject row,String... names) throws Exception {
        if (row.length()!=names.length) throw invalid();
        for (String name:names) if (!row.has(name)) throw invalid();
    }

    private static void compatible(JSONObject mod) throws Exception {
        String id=mod.getString("Id");
        if (id.length()>80 || !id.matches("[a-z][a-z0-9-]*(?:\\.[a-z0-9][a-z0-9-]*)+") ||
            id.equals("qingmo.hong") || id.equals("qingmo.base")) throw invalid();
        int version=integer(mod,"Version",1,Integer.MAX_VALUE);
        int requiresVersion=integer(mod,"RequiresVersion",1,Integer.MAX_VALUE);
        JSONArray patches=mod.getJSONArray("Patches");
        if(DataModFormat.isData(mod)){DataModFormat.manifest(mod);return;}
        if(mod.has("Data")&&!mod.isNull("Data"))throw invalid();
        if (TOOLS_ID.equals(id) || PORTRAIT_EDITOR_ID.equals(id) || ADVENTURE_MATERIALS_ID.equals(id)) {
            if (version!=1 || !"qingmo.base".equals(mod.get("Requires")) || requiresVersion!=1 || patches.length()!=0)
                throw new IOException("工具模组版本不兼容：" + id);
            return;
        }
        if (!"qingmo.hong".equals(mod.get("Requires")) || requiresVersion!=1)
            throw new IOException("模组要求的洪玄公内容包版本与当前游戏不兼容。");
        if (patches.length()!=1) throw invalid();
        JSONObject patch=patches.getJSONObject(0);
        fields(patch,"CardId","FirstSkillDamagePercent");
        integer(patch,"CardId",1900040001,1900040001);
        integer(patch,"FirstSkillDamagePercent",50,200);
    }

    private static final class Import {
        final JSONObject manifest;
        final File dataArchive;
        Import(JSONObject manifest, File dataArchive) { this.manifest=manifest; this.dataArchive=dataArchive; }
    }

    private static Import readMod(File source) throws Exception {
        if (!source.isFile() || source.length()==0)
            throw new IOException("所选模组 ZIP 不可读或为空。");
        try (ZipFile zip = new ZipFile(source)) {
            ZipEntry entry = zip.getEntry("manifest.json");
            if (zip.size()>66 || entry==null || entry.isDirectory())
                throw new IOException("模组 ZIP 缺少根目录的 manifest.json。");
            Set<String> names=new HashSet<>();Enumeration<? extends ZipEntry> all=zip.entries();
            while(all.hasMoreElements())if(!names.add(all.nextElement().getName().toLowerCase(Locale.ROOT)))throw invalid();
            try (InputStream input=zip.getInputStream(entry)) {
                JSONObject mod=new JSONObject(read(input));
                DataModFormat.fields(mod,new String[]{"Id","Version","Requires","RequiresVersion","Patches"},"Data");
                compatible(mod);
                if (DataModFormat.isData(mod)) {
                    DataModFormat.read(zip,mod);
                    return new Import(mod,source);
                }
                if (zip.size()!=1) throw invalid();
                return new Import(mod,null);
            }
        }
    }

    static String[] gameContent(File state) throws Exception {
        JSONArray installed = profile(state).getJSONArray("Mods");
        JSONArray gameplay = new JSONArray();
        boolean portraitEditor = false;
        for (int i = 0; i < installed.length(); i++) {
            JSONObject mod = installed.getJSONObject(i);
            if (mod.getBoolean("Disabled")) continue;
            if (PORTRAIT_EDITOR_ID.equals(mod.getString("Id"))) portraitEditor = true;
            else gameplay.put(mod);
        }
        return new String[] {
            new JSONObject().put("Version", 1).put("Mods", gameplay).toString(), portraitEditor ? "1" : "0"
        };
    }

    static JSONObject execute(File state,String action,String id,File input,boolean running) throws Exception {
        JSONObject profile=profile(state);
        JSONArray mods=profile.getJSONArray("Mods");
        if (action.equals("mods")) {
            JSONArray entries=new JSONArray();
            JSONArray enabled=new JSONArray();
            for (int i=0;i<mods.length();i++) {
                JSONObject mod=mods.getJSONObject(i);
                String modId=mod.getString("Id");
                String name = TOOLS_ID.equals(modId) ? "调试工具与大佬商店" :
                    PORTRAIT_EDITOR_ID.equals(modId) ? "立绘编辑器" :
                    ADVENTURE_MATERIALS_ID.equals(modId) ? "冒险材料掉落 ×150" : modId;
                entries.put(new JSONObject().put("id",modId).put("name",name)
                    .put("version",mod.getInt("Version"))
                    .put("enabled",!mod.getBoolean("Disabled")));
                if(!mod.getBoolean("Disabled"))enabled.put(mod);
            }
            return new JSONObject().put("mods",entries).put("gameRunning",running)
                .put("configuration",new JSONObject().put("Version",1).put("Mods",enabled));
        }

        if (action.equals("modImport")) {
            Import imported=readMod(input);
            JSONObject mod=imported.manifest;
            int existing=find(mods,mod.getString("Id"));
            if (existing>=0 && mods.getJSONObject(existing).getInt("Version")>=mod.getInt("Version"))
                throw new IOException("已安装该模组。");
            if (existing<0 && mods.length()>=32) throw new IOException("最多可安装 32 个模组。");
            mod.put("Disabled",existing<0 || mods.getJSONObject(existing).getBoolean("Disabled"));
            if(imported.dataArchive!=null)DataModFormat.install(state,imported.dataArchive,mod);
            if (existing>=0) mods.put(existing,mod); else mods.put(mod);
        } else if (action.equals("modApplyConfiguration")) {
            JSONArray selected=parseProfile(id).getJSONArray("Mods");
            for(int i=0;i<mods.length();i++){
                JSONObject old=mods.getJSONObject(i);
                if(find(selected,old.getString("Id"))<0)selected.put(old.put("Disabled",true));
            }
            if(selected.length()>32)throw new IOException("应用配置后将超过 32 个模组，请先移除不用的模组。");
            profile.put("Mods",selected);
        } else {
            int index=find(mods,id);
            if (index<0) throw new IOException("模组已移除，请刷新列表。");
            JSONObject mod=mods.getJSONObject(index);
            switch (action) {
                case "modEnable":
                    compatible(mod);
                    for (int i=0;i<mods.length();i++) {
                        JSONObject other=mods.getJSONObject(i);
                        if (i==index || other.getBoolean("Disabled")) continue;
                        compatible(other);
                        if (mod.getJSONArray("Patches").length()!=0 && other.getJSONArray("Patches").length()!=0)
                            throw new IOException("已启用修改同一技能的模组，请先停用。");
                    }
                    mod.put("Disabled",false);
                    break;
                case "modDisable": mod.put("Disabled",true); break;
                case "modRemove":
                    JSONArray remaining=new JSONArray();
                    for(int i=0;i<mods.length();i++)if(i!=index)remaining.put(mods.getJSONObject(i));
                    profile.put("Mods",remaining);
                    break;
                default: throw new IOException("未知模组操作。");
            }
        }
        JSONArray chosen=profile.getJSONArray("Mods");
        Set<String> owned=new HashSet<>();
        for(int i=0;i<chosen.length();i++){
            JSONObject mod=chosen.getJSONObject(i);
            if(!mod.getBoolean("Disabled")&&DataModFormat.isData(mod)){DataModFormat.require(state,mod,owned);continue;}
        }
        String content=profile.toString();
        parseProfile(content);
        if(content.getBytes(java.nio.charset.StandardCharsets.UTF_8).length>MAX_JSON)throw new IOException("模组配置文件过大。");
        SharedWorkspace.atomic(state,content);
        return execute(state,"mods",null,null,running);
    }

    private static int find(JSONArray rows,String id) throws JSONException {
        for (int i=0;i<rows.length();i++)
            if (rows.getJSONObject(i).getString("Id").equals(id)) return i;
        return -1;
    }
}
