package local.bnsm.bridge;

import org.json.*;
import java.io.*;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.util.*;
import java.util.zip.*;

/** Offline parser for the same data-only API used by the client and C# host. */
final class DataModFormat {
    static final String REQUIREMENT="qingmo.data-mods";
    static final int MAX_RULES=8*1024*1024, MAX_IMAGE=64*1024*1024;
    static IOException invalid(){return new IOException("数据模组的文件、字段或接口版本无效。");}
    static void fields(JSONObject value,String[] required,String... optional)throws Exception{
        Set<String> allowed=new HashSet<>(Arrays.asList(required));allowed.addAll(Arrays.asList(optional));
        for(String key:required)if(!value.has(key))throw invalid();
        Iterator<String> keys=value.keys();while(keys.hasNext())if(!allowed.contains(keys.next()))throw invalid();
    }
    static int number(JSONObject row,String key,int min,int max)throws Exception{
        Object value=row.get(key);if(!(value instanceof Integer||value instanceof Long))throw invalid();
        long n=((Number)value).longValue();if(n<min||n>max)throw invalid();return (int)n;
    }
    static boolean isData(JSONObject mod)throws Exception{return REQUIREMENT.equals(mod.getString("Requires"));}
    static List<JSONObject> files(JSONObject mod)throws Exception{
        JSONObject data=mod.getJSONObject("Data");List<JSONObject> result=new ArrayList<>();result.add(data.getJSONObject("Rules"));
        JSONArray assets=data.getJSONArray("Assets");for(int i=0;i<assets.length();i++)result.add(assets.getJSONObject(i));return result;
    }
    static void manifest(JSONObject mod)throws Exception{
        number(mod,"RequiresVersion",1,2);
        if(mod.getJSONArray("Patches").length()!=0)throw invalid();
        JSONObject data=mod.getJSONObject("Data");fields(data,new String[]{"Rules","Assets"});
        if(data.getJSONArray("Assets").length()>64)throw invalid();
        Set<String> names=new HashSet<>();names.add("manifest.json");
        List<JSONObject> files=files(mod);
        for(int i=0;i<files.size();i++){
            JSONObject file=files.get(i);fields(file,new String[]{"Path","Sha256","Bytes"},"Width","Height");
            String path=file.getString("Path"),hash=file.getString("Sha256");
            if(!path.matches("[a-zA-Z0-9][a-zA-Z0-9_./-]{0,159}")||!hash.matches("[a-f0-9]{64}")||!names.add(path.toLowerCase(Locale.ROOT)))throw invalid();
            for(String part:path.split("/",-1))if(part.isEmpty()||part.equals(".")||part.equals(".."))throw invalid();
            number(file,"Bytes",1,i==0?MAX_RULES:MAX_IMAGE);
            if(i==0){if(!path.endsWith(".json")||file.optInt("Width",0)!=0||file.optInt("Height",0)!=0)throw invalid();}
            else{
                int width=number(file,"Width",1,8192),height=number(file,"Height",1,8192);
                if(!path.endsWith(".png")||(long)width*height>32*1024*1024)throw invalid();
            }
        }
    }
    static byte[] bytes(InputStream input,int length)throws Exception{
        ByteArrayOutputStream result=new ByteArrayOutputStream(Math.min(length,32768));byte[] buffer=new byte[32768];int n;
        while((n=input.read(buffer))!=-1){if(result.size()+n>length)throw invalid();result.write(buffer,0,n);}
        if(result.size()!=length)throw invalid();return result.toByteArray();
    }
    static String hash(byte[] data)throws Exception{
        StringBuilder result=new StringBuilder(64);for(byte value:MessageDigest.getInstance("SHA-256").digest(data))result.append(String.format(Locale.ROOT,"%02x",value&255));return result.toString();
    }
    static long u32(byte[] raw,int offset){return ((long)(raw[offset]&255)<<24)|((long)(raw[offset+1]&255)<<16)|((long)(raw[offset+2]&255)<<8)|(raw[offset+3]&255);}
    static void verify(JSONObject file,byte[] raw)throws Exception{
        if(raw.length!=file.getInt("Bytes")||!hash(raw).equals(file.getString("Sha256")))throw new IOException("模组文件校验失败："+file.getString("Path"));
        if(file.optInt("Width",0)>0&&(raw.length<33||u32(raw,0)!=0x89504e47L||u32(raw,4)!=0x0d0a1a0aL||u32(raw,8)!=13||u32(raw,12)!=0x49484452L||u32(raw,16)!=file.getInt("Width")||u32(raw,20)!=file.getInt("Height")))throw invalid();
    }
    static void stream(JSONObject file,InputStream input,OutputStream output)throws Exception{
        MessageDigest digest=MessageDigest.getInstance("SHA-256");byte[] buffer=new byte[32768],header=new byte[33];long length=0;int n;
        while((n=input.read(buffer))!=-1){
            if(length+n>file.getInt("Bytes"))throw invalid();
            if(length<header.length)System.arraycopy(buffer,0,header,(int)length,Math.min(n,header.length-(int)length));
            digest.update(buffer,0,n);if(output!=null)output.write(buffer,0,n);length+=n;
        }
        StringBuilder actual=new StringBuilder(64);for(byte b:digest.digest())actual.append(String.format(Locale.ROOT,"%02x",b&255));
        if(length!=file.getInt("Bytes")||!actual.toString().equals(file.getString("Sha256")))throw invalid();
        if(file.optInt("Width",0)>0&&(length<33||u32(header,0)!=0x89504e47L||u32(header,4)!=0x0d0a1a0aL||u32(header,8)!=13||u32(header,12)!=0x49484452L||u32(header,16)!=file.getInt("Width")||u32(header,20)!=file.getInt("Height")))throw invalid();
    }
    static Map<String,byte[]> read(ZipFile zip,JSONObject mod)throws Exception{
        manifest(mod);List<JSONObject> expected=files(mod);
        if(zip.size()!=expected.size()+1)throw invalid();
        Map<String,byte[]> result=new LinkedHashMap<>();
        for(JSONObject file:expected){
            ZipEntry entry=zip.getEntry(file.getString("Path"));if(entry==null||entry.isDirectory()||entry.getSize()!=file.getInt("Bytes"))throw invalid();
            if(file==expected.get(0)){
                byte[] raw;try(InputStream input=zip.getInputStream(entry)){raw=bytes(input,file.getInt("Bytes"));}
                verify(file,raw);result.put(file.getString("Sha256"),raw);
            }else try(InputStream input=zip.getInputStream(entry)){stream(file,input,null);}
        }
        portraitAssets(rules(result.get(expected.get(0).getString("Sha256")),null),mod);
        return Collections.emptyMap();
    }
    static void install(File state,File archive,JSONObject mod)throws Exception{
        File folder=new File(state.getParentFile(),"mod-data");if(!folder.isDirectory()&&!folder.mkdirs())throw new IOException("无法创建模组目录。");
        try(ZipFile zip=new ZipFile(archive)){
            for(JSONObject file:files(mod)){
                ZipEntry entry=zip.getEntry(file.getString("Path"));if(entry==null)throw invalid();
                File pending=File.createTempFile("mod-",".pending",folder),target=new File(folder,file.getString("Sha256"));
                try{
                    try(InputStream input=zip.getInputStream(entry);FileOutputStream output=new FileOutputStream(pending)){
                        stream(file,input,output);output.flush();output.getFD().sync();
                    }
                    try{java.nio.file.Files.move(pending.toPath(),target.toPath(),java.nio.file.StandardCopyOption.ATOMIC_MOVE,java.nio.file.StandardCopyOption.REPLACE_EXISTING);}
                    catch(java.nio.file.AtomicMoveNotSupportedException unsupported){java.nio.file.Files.move(pending.toPath(),target.toPath(),java.nio.file.StandardCopyOption.REPLACE_EXISTING);}
                }finally{if(pending.exists())pending.delete();}
            }
        }
    }
    static void scalar(Object input,String type)throws Exception{
        if(!(input instanceof String)||((String)input).length()>8192)throw invalid();String value=(String)input;
        if(type.equals("String"))return;
        if(type.equals("Boolean")){if(!value.equalsIgnoreCase("true")&&!value.equalsIgnoreCase("false"))throw invalid();return;}
        if(type.equals("Single")||type.equals("Double")){
            double n=Double.parseDouble(value);if(Double.isNaN(n)||Double.isInfinite(n)||(type.equals("Single")&&Math.abs(n)>Float.MAX_VALUE))throw invalid();return;
        }
        if(type.equals("Int32")||type.equals("UInt32")||type.equals("Int64")||type.equals("UInt64")){
            java.math.BigInteger n=new java.math.BigInteger(value),low=java.math.BigInteger.ZERO,high;
            if(type.equals("Int32")){low=java.math.BigInteger.valueOf(Integer.MIN_VALUE);high=java.math.BigInteger.valueOf(Integer.MAX_VALUE);}
            else if(type.equals("UInt32"))high=new java.math.BigInteger("4294967295");
            else if(type.equals("Int64")){low=java.math.BigInteger.valueOf(Long.MIN_VALUE);high=java.math.BigInteger.valueOf(Long.MAX_VALUE);}
            else high=new java.math.BigInteger("18446744073709551615");
            if(n.compareTo(low)<0||n.compareTo(high)>0)throw invalid();return;
        }
        if(!DataModFields.enumeration(type,value))throw invalid();
    }
    static JSONObject rules(byte[] raw,Set<String> owned)throws Exception{
        if(raw.length>MAX_RULES)throw invalid();String text=SaveArchiveReader.json(raw);JsonDocumentPatch.validateUnique(text);
        JSONObject data=new JSONObject(text);fields(data,new String[]{"Schema","Rows"},"Policies","Portraits","Skins");
        number(data,"Schema",1,1);JSONArray rows=data.getJSONArray("Rows");if(rows.length()>4096)throw invalid();
        Set<String> local=new HashSet<>();int total=0;
        for(int i=0;i<rows.length();i++){
            JSONObject row=rows.getJSONObject(i);fields(row,new String[]{"Table","Id","Fields"},"TemplateId");
            String table=row.getString("Table"),key=table+"/"+number(row,"Id",1,Integer.MAX_VALUE);
            if(!Arrays.asList("Card","Skill","Effect","Enchant","Transcendence").contains(table)||!local.add(key)||(owned!=null&&!owned.add("row/"+key)))throw new IOException("多个模组修改同一数据行或规则无效："+key);
            if(row.has("TemplateId"))number(row,"TemplateId",0,Integer.MAX_VALUE);
            JSONArray changes=row.getJSONArray("Fields");total+=changes.length();if(changes.length()>2048||total>60000)throw invalid();
            Set<String> paths=new HashSet<>();
            for(int j=0;j<changes.length();j++){
                JSONObject field=changes.getJSONObject(j);fields(field,new String[]{"Path"},"Value","Values");String path=field.getString("Path");
                String identity=table.equals("Enchant")?"SkillEnchantGroupID":table.equals("Transcendence")?"CardId":"Id";
                if(path.length()>180||path.equals(identity)||!paths.add(path)||!path.matches("[A-Za-z][A-Za-z0-9_]*(?:\\[[0-9]{1,3}\\])?(?:\\.[A-Za-z][A-Za-z0-9_]*(?:\\[[0-9]{1,3}\\])?){0,4}")||field.has("Value")==field.has("Values"))throw invalid();
                java.util.regex.Matcher indices=java.util.regex.Pattern.compile("\\[([0-9]+)\\]").matcher(path);while(indices.find())if(Integer.parseInt(indices.group(1))>255)throw invalid();
                String normalized=path.replaceAll("\\[[0-9]+\\]","[]"),kind=DataModFields.kind(table,normalized);
                if(kind==null&&normalized.endsWith("[]")){kind=DataModFields.kind(table,normalized.substring(0,normalized.length()-2));if(kind!=null&&kind.startsWith("List:"))kind=kind.substring(5);}
                if(kind==null)throw new IOException("模组包含不支持的数据字段："+table+"."+path);
                if(kind.startsWith("List:")){JSONArray list=field.getJSONArray("Values");if(list.length()>256)throw invalid();for(int n=0;n<list.length();n++)scalar(list.get(n),kind.substring(5));}
                else scalar(field.get("Value"),kind);
            }
        }
        JSONArray policies=data.optJSONArray("Policies");local.clear();
        if(policies!=null){if(policies.length()>4096)throw invalid();for(int i=0;i<policies.length();i++){
            JSONObject p=policies.getJSONObject(i);fields(p,new String[]{"Table","Id"},"Flags","VoiceCardId","Background");
            String table=p.getString("Table"),key=table+"/"+number(p,"Id",1,Integer.MAX_VALUE);
            if(!local.add(key)||(owned!=null&&!owned.add("policy/"+key)))throw invalid();
            List<String> allowed=table.equals("Card")?Arrays.asList("HideRelations","ExcludeCompetitive","RefillSpiritOnRevive","NoUniversalFragments","UseNativeGrowth"):table.equals("Skill")?Arrays.asList("IncludeChilledCaster","NativeBeliefTooltip"):table.equals("Effect")?Arrays.asList("DispelGuard","OpeningImmunity"):null;
            if(allowed==null)throw invalid();JSONArray flags=p.optJSONArray("Flags");Set<String> found=new HashSet<>();
            if(flags!=null)for(int n=0;n<flags.length();n++){String flag=flags.getString(n);if(!allowed.contains(flag)||!found.add(flag))throw invalid();}
            if(p.has("VoiceCardId")&&(number(p,"VoiceCardId",0,Integer.MAX_VALUE)>0&&!table.equals("Card")))throw invalid();
            String bg=p.optString("Background","");if(!bg.isEmpty()&&(!table.equals("Skill")||bg.length()>80||!bg.matches("SKILLBG_[A-Z0-9_]+")))throw invalid();
        }}
        JSONArray portraits=data.optJSONArray("Portraits");local.clear();
        if(portraits!=null){if(portraits.length()>128)throw invalid();for(int i=0;i<portraits.length();i++){
            JSONObject p=portraits.getJSONObject(i);fields(p,new String[]{"Cards","Image","Frame","Selected","Detail","Attack","Viewer","Avatar"},"ViewerImage","ThumbnailImage","FitDetail");
            if(p.has("FitDetail")&&!(p.get("FitDetail") instanceof Boolean))throw invalid();
            JSONArray cards=p.getJSONArray("Cards");if(cards.length()<1||cards.length()>64)throw invalid();
            for(int n=0;n<cards.length();n++){Object id=cards.get(n);if(!(id instanceof Integer)||((Integer)id)<1||!local.add(id.toString())||(owned!=null&&!owned.add("portrait/"+id)))throw invalid();}
            portraitRects(p);
        }}
        if(data.has("Skins")){
            JSONArray skins=data.getJSONArray("Skins");if(skins.length()>32)throw invalid();local.clear();
            for(int i=0;i<skins.length();i++){
                JSONObject skin=skins.getJSONObject(i);
                fields(skin,new String[]{"Id","Ancestor","Price","Health","MoveResist","Name","Credit","Art"},"Model");
                String id="skin/"+number(skin,"Id",1900061000,1900099999);
                if(!local.add(id)||(owned!=null&&!owned.add(id)))throw invalid();
                number(skin,"Ancestor",1,Integer.MAX_VALUE);number(skin,"Price",1,1000000);
                number(skin,"Health",0,100000);number(skin,"MoveResist",0,100);
                String name=skin.getString("Name"),credit=skin.getString("Credit");
                if(name.trim().isEmpty()||name.length()>48||credit.length()>64)throw invalid();
                JSONObject art=skin.getJSONObject("Art");
                fields(art,new String[]{"Image","Frame","Selected","Detail","Attack","Viewer","Avatar"},"ViewerImage","ThumbnailImage","FitDetail");
                if(art.has("FitDetail")&&!(art.get("FitDetail") instanceof Boolean))throw invalid();
                portraitRects(art);
                if(skin.has("Model")){
                    JSONObject model=skin.getJSONObject("Model");fields(model,new String[]{"Mesh","Groups","Colors"},"Atlas");
                    JSONArray colors=model.getJSONArray("Colors");
                    if(colors.length()<1||colors.length()>8||!model.getString("Mesh").matches("[a-zA-Z0-9_]{1,64}")||
                        !model.getString("Groups").matches("[0-"+colors.length()+"-]{1,16000}"))throw invalid();
                    for(int j=0;j<colors.length();j++)if(!colors.getString(j).matches("[a-fA-F0-9]{6}"))throw invalid();
                }
            }
        }
        return data;
    }
    private static void portraitRects(JSONObject p)throws Exception{
        for(String name:Arrays.asList("Frame","Selected","Detail","Attack","Viewer","Avatar")){
            JSONArray rect=p.getJSONArray(name);if(rect.length()!=4)throw invalid();double[] values=new double[4];
            for(int n=0;n<4;n++){if(!(rect.get(n) instanceof Number))throw invalid();values[n]=rect.getDouble(n);if(Double.isNaN(values[n])||Double.isInfinite(values[n]))throw invalid();}
            if(values[0]<0||values[1]<0||values[2]<=0||values[3]<=0||(!name.equals("Avatar")&&(values[0]+values[2]>1.00001||values[1]+values[3]>1.00001)))throw invalid();
        }
    }
    static void portraitAssets(JSONObject rules,JSONObject mod)throws Exception{
        JSONArray portraits=rules.optJSONArray("Portraits"),skins=rules.optJSONArray("Skins");
        List<JSONObject> artwork=new ArrayList<>();
        if(portraits!=null)for(int i=0;i<portraits.length();i++)artwork.add(portraits.getJSONObject(i));
        if(skins!=null&&skins.length()>0){
            number(mod,"RequiresVersion",2,2);
            for(int i=0;i<skins.length();i++)artwork.add(skins.getJSONObject(i).getJSONObject("Art"));
        }
        Map<String,JSONObject> assets=new HashMap<>();JSONArray list=mod.getJSONObject("Data").getJSONArray("Assets");
        for(int i=0;i<list.length();i++)assets.put(list.getJSONObject(i).getString("Path"),list.getJSONObject(i));
        if(skins!=null)for(int i=0;i<skins.length();i++){
            JSONObject model=skins.getJSONObject(i).optJSONObject("Model");
            if(model==null||model.optString("Atlas","").isEmpty())continue;
            JSONObject atlas=assets.get(model.getString("Atlas"));
            if(atlas==null||atlas.getInt("Width")>2048||atlas.getInt("Height")>2048||atlas.getInt("Width")%2!=0)throw invalid();
        }
        for(JSONObject p:artwork){
            String image=p.getString("Image"),viewer=p.optString("ViewerImage",image),thumb=p.optString("ThumbnailImage",image);
            if(viewer.isEmpty())viewer=image;if(thumb.isEmpty())thumb=image;
            if(!assets.containsKey(image)||!assets.containsKey(viewer)||!assets.containsKey(thumb))throw invalid();
            JSONArray crop=p.getJSONArray("Avatar");JSONObject file=assets.get(thumb);
            if(crop.getDouble(0)+crop.getDouble(2)>file.getInt("Width")||crop.getDouble(1)+crop.getDouble(3)>file.getInt("Height"))throw invalid();
        }
    }
    static void require(File state,JSONObject mod,Set<String> owned)throws Exception{
        manifest(mod);List<JSONObject> descriptors=files(mod);byte[] rules=null;
        for(JSONObject file:descriptors){
            File source=new File(state.getParentFile(),"mod-data/"+file.getString("Sha256"));if(!source.isFile()||source.length()!=file.getInt("Bytes"))throw new IOException("请先导入此版本的完整模组 ZIP。");
            if(file==descriptors.get(0)){try(InputStream input=new FileInputStream(source)){rules=bytes(input,file.getInt("Bytes"));}verify(file,rules);}
            else try(InputStream input=new FileInputStream(source)){stream(file,input,null);}
        }
        portraitAssets(rules(rules,owned),mod);
    }
}
