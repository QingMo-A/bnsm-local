import local.bnsm.bridge.*;
import java.io.*;
import java.lang.management.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.util.*;
import java.util.zip.*;
import org.json.*;

/** Synthetic large original-format archive; timings are desktop AOSP contracts, not phone claims. */
public final class AndroidExportPerformanceContract {
    static int checks;
    static void check(boolean value,String message)throws Exception{if(!value)throw new Exception(message);checks++;}
    static long millis(long start){return (System.nanoTime()-start)/1000000;}
    static long collections(){long total=0;for(GarbageCollectorMXBean gc:ManagementFactory.getGarbageCollectorMXBeans())total+=Math.max(0,gc.getCollectionCount());return total;}
    static void entry(ZipOutputStream zip,String name,byte[] data)throws Exception{zip.putNextEntry(new ZipEntry(name));zip.write(data);zip.closeEntry();}
    public static void main(String[] args)throws Exception{
        boolean baseline=Arrays.asList(args).contains("--baseline");
        String row="{\"Uid\":910001,\"TutorialStatus\":18446744073709551615,\"Cards\":[{\"Level\":99,\"Exp\":123456789,\"Skills\":[99,99,99,99],\"Name\":\"\\u79e6\\u4e49\\u7edd\"}],\"Enabled\":true,\"Pending\":null,\"Factor\":-1.25e+3}";
        StringBuilder data=new StringBuilder(8*1024*1024);data.append("{\"Schema\":1,\"Samples\":[");
        for(int i=0;i<40000;i++){if(i>0)data.append(',');data.append(row);}data.append("]}");
        String document=data.toString();byte[] bytes=document.getBytes(StandardCharsets.UTF_8);
        JsonDocumentPatch.validate(document); // Warm up the identical validator entry point.
        long gc=collections();JSONArray times=new JSONArray();
        for(int i=0;i<3;i++){long started=System.nanoTime();JsonDocumentPatch.validate(document);times.put(millis(started));}
        check(JsonDocumentPatch.replace("{\"ManagementRequests\":[],\"opaque\":"+document+"}","ManagementRequests","[1]").contains("\"opaque\":"+document),"Large opaque document remains byte-exact after queue patch");
        String[] valid={"0","-0","18446744073709551615","1e999999","-1.25E+03","[true,false,null]","{\"\\u0061\":\"x\\n\\\\\\\"\"}"," \r\n\t[0] "};
        for(String value:valid){JsonDocumentPatch.validate(value);checks++;}
        String[] invalid={"", "01", "-01", "+1", "1.", ".1", "1e", "1e+", "--1", "[1,]", "{\"a\":1,}", "[true false]", "True", "null x", "\"\\x\"", "\"\\u123z\"", "\"x\n\"", "[", "{\"a\" 1}"};
        for(String value:invalid){boolean failed=false;try{JsonDocumentPatch.validate(value);}catch(Exception e){failed=true;}check(failed,"Malformed JSON rejected: "+value);}
        boolean deep=false;try{JsonDocumentPatch.validate("[".repeat(140)+"0"+"]".repeat(140));}catch(Exception e){deep=true;}check(deep,"Excessive nesting rejected");
        File files=Files.createTempDirectory(Path.of("Verification/android-manager-contract"),"export-perf-").toFile();
        File save=new File(files,"large.bnsm-save.zip");byte[] players="[]".getBytes(StandardCharsets.UTF_8);
        JSONObject manifest=new JSONObject().put("Product","BnsmLocalGame").put("ArchiveVersion",1).put("Name","Synthetic export benchmark").put("CreatedUtc","2026-11-09T00:00:00Z")
            .put("Files",new JSONObject().put("players.json",SaveArchiveReader.hash(players)).put("bot-world.json",SaveArchiveReader.hash(bytes)));
        try(ZipOutputStream zip=new ZipOutputStream(new BufferedOutputStream(new FileOutputStream(save)))){entry(zip,"players.json",players);entry(zip,"bot-world.json",bytes);entry(zip,"archive.json",manifest.toString().getBytes(StandardCharsets.UTF_8));}
        File external=new File(files,"external");Map<String,byte[]> expectedLogs=new LinkedHashMap<>();Random random=new Random(39);
        for(String group:new String[]{"client","server"})for(int i=0;i<4;i++){
            String name=group+(i==0?"":"."+i)+".log";File dir=group.equals("client")?new File(external,"Diagnostics"):new File(files,"EmbeddedServer/Diagnostics");dir.mkdirs();
            byte[] log=new byte[1024*1024];random.nextBytes(log);for(int n=0;n<log.length;n++)log[n]=(byte)(n%120==119?'\n':"0123456789abcdef".charAt(log[n]&15));
            Files.write(new File(dir,name).toPath(),log);expectedLogs.put("logs/"+group+"/"+name,log);
        }
        SharedWorkspace workspace=new SharedWorkspace(files,external);long start=System.nanoTime();File bundle=workspace.bundle(save,"Synthetic large archive benchmark","");long bundleMillis=millis(start);
        Map<String,byte[]> restored=SaveArchiveReader.read(bundle);
        check(Arrays.equals(restored.get("bot-world.json"),bytes),"Large nested archive preserves every byte including UInt64.MaxValue");
        JSONObject info=SharedWorkspace.bundleInfo(bundle);
        check(info.getBoolean("saveFilesIncluded")&&info.getLong("saveBytes")==save.length(),"Large bundle describes its actual save");
        try(ZipFile zip=new ZipFile(bundle)){for(Map.Entry<String,byte[]> log:expectedLogs.entrySet())check(Arrays.equals(zip.getInputStream(zip.getEntry(log.getKey())).readAllBytes(),log.getValue()),"Complete diagnostic log retained: "+log.getKey());}
        if(!baseline){
            try(ZipFile zip=new ZipFile(bundle)){check(zip.getEntry("save.bnsm-save.zip").getMethod()==ZipEntry.STORED,"Already compressed snapshot is stored without recompression");}
            check(info.getJSONObject("exportPerformance").getLong("saveValidationMs")>=0,"Bundle contains validation timing");
            check(info.getJSONObject("exportPerformance").getLong("logBytes")==8L*1024*1024,"Streaming metrics describe every exported log byte");
        }
        JSONObject result=new JSONObject().put("passed",true).put("checks",checks).put("synthetic",true).put("phoneUsed",false).put("jsonRuntime","Pinned Android AOSP org.json")
            .put("documentBytes",bytes.length).put("logBytes",8L*1024*1024).put("validationMs",times).put("gcCollections",collections()-gc).put("bundleMs",bundleMillis).put("saveBytes",save.length()).put("bundleBytes",bundle.length());
        Files.writeString(Path.of("Verification/android-manager-contract/export-performance"+(baseline?"-baseline":"")+".json"),result.toString(2));
        System.out.println(result.toString());
    }
}
