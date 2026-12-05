import local.bnsm.bridge.*;
import java.io.*;
import java.nio.file.*;
import java.util.*;
import java.util.zip.*;
import org.json.*;

/** Real archive import/locking/byte-preservation tests against Android's AOSP JSON parser. */
public class AndroidSaveImportContract {
    static int checks;interface Action{void run()throws Exception;}
    static void check(boolean value,String label)throws Exception{if(!value)throw new Exception(label);checks++;}
    static void reject(Action action,String label)throws Exception{try{action.run();}catch(Exception e){checks++;return;}throw new Exception(label);}
    static String id(){return UUID.randomUUID().toString().replace("-","");}
    static File rewrite(File source,File destination,String entry,byte[] value)throws Exception{
        try(ZipFile original=new ZipFile(source);ZipOutputStream out=new ZipOutputStream(new FileOutputStream(destination))){
            Enumeration<? extends ZipEntry> it=original.entries();boolean found=false;
            while(it.hasMoreElements()){ZipEntry e=it.nextElement();out.putNextEntry(new ZipEntry(e.getName()));
                if(e.getName().equals(entry)){out.write(value);found=true;}else try(InputStream in=original.getInputStream(e)){in.transferTo(out);}out.closeEntry();}
            if(!found){out.putNextEntry(new ZipEntry(entry));out.write(value);out.closeEntry();}
        }return destination;
    }
    public static void main(String[] args)throws Exception{
        File root=new File(args[0]);root.mkdirs();SharedWorkspace files=new SharedWorkspace(root,new File(root,"external"));
        String original=files.change("new",null,"原进度").getString("id");File archive=files.exportProfile(original);
        byte[] index=Files.readAllBytes(new File(root,"EmbeddedServer/Saves/workspace.json").toPath());
        String request=id();JSONObject imported=files.importProfile(archive,"导入的进度",request);
        check(imported.getString("id").equals(request)&&!imported.getBoolean("selected"),"Imports create a separate inactive profile");
        check(Arrays.equals(index,Files.readAllBytes(new File(root,"EmbeddedServer/Saves/workspace.json").toPath())),"Active profile remains byte-for-byte unchanged");
        check(files.list().getJSONArray("profiles").length()==2,"Original and imported progress both retained");
        check(files.importProfile(archive,"导入的进度",request).getBoolean("repeated")&&files.list().getJSONArray("profiles").length()==2,"Same request receipt cannot duplicate import");
        reject(()->files.importProfile(archive,"另一个名称",request),"Request cannot overwrite a prior profile");
        try(SharedWorkspace.Lease lease=files.acquire()){reject(()->files.importProfile(archive,"运行时不应导入",id()),"Running game blocks import before data mutation");}
        File bundle=files.bundle(archive,"import fixture");files.importProfile(bundle,"总包导入",id());
        check(files.list().getJSONArray("profiles").length()==3,"Combined save/log bundle unwraps its original archive");
        File logOnly=files.bundle(null,"");
        try{files.importProfile(logOnly,"错误包",id());throw new Exception("Logs-only bundle should reject");}catch(IOException e){check(e.getMessage().contains("日志包"),"Logs-only bundle gets a clear specific error");}
        int count=files.list().getJSONArray("profiles").length();
        File bad=rewrite(archive,new File(root,"bad-hash.zip"),"players.json","[1]".getBytes());
        reject(()->files.importProfile(bad,"损坏存档",id()),"Checksum mismatch rejects before profile creation");
        File traversal=rewrite(archive,new File(root,"traversal.zip"),"../escape.json","{}".getBytes());
        reject(()->files.importProfile(traversal,"路径越界",id()),"ZIP traversal is rejected");
        File junk=new File(root,"junk.zip");Files.writeString(junk.toPath(),"not a ZIP");reject(()->files.importProfile(junk,"错误文件",id()),"Non-ZIP rejected");
        File incomplete=new File(root,"incomplete.zip");try(ZipOutputStream zip=new ZipOutputStream(new FileOutputStream(incomplete))){zip.putNextEntry(new ZipEntry("players.json"));zip.write("[]".getBytes());}
        reject(()->files.importProfile(incomplete,"缺校验清单",id()),"Missing original archive manifest rejected");
        File big=new File(root,"large.zip");try(ZipOutputStream zip=new ZipOutputStream(new FileOutputStream(big))){zip.putNextEntry(new ZipEntry("players.json"));byte[] block=new byte[1024*1024];for(int i=0;i<65;i++)zip.write(block);}
        reject(()->files.importProfile(big,"超大解压文件",id()),"Decompressed size limit is enforced before loading JSON");
        check(count==files.list().getJSONArray("profiles").length(),"Rejected imports create no profiles and preserve current data");
        File sourceWorld=new File(root,"EmbeddedServer/Saves/profiles/"+original+"/saves/bot-world.json");
        String world="{\"Schema\":1,\"Bots\":[{\"Profile\":{\"TutorialStatus\":18446744073709551615}}]}";Files.writeString(sourceWorld.toPath(),world);
        File opaque=files.exportProfile(original);String opaqueId=files.importProfile(opaque,"原始人机数据",id()).getString("id");
        check(Files.readString(new File(root,"EmbeddedServer/Saves/profiles/"+opaqueId+"/saves/bot-world.json").toPath()).equals(world),"UInt64 sentinel and opaque save bytes survive import exactly");
        SharedWorkspace fresh=new SharedWorkspace(new File(root,"fresh"),null);String first=fresh.importProfile(archive,"首次导入",id()).getString("id");
        check(fresh.list().getString("activeProfileId").equals(first)&&fresh.list().getJSONArray("profiles").length()==1,"First import selects its single profile without creating a blank save");
        File interruptedRoot=new File(root,"interrupted");File partial=new File(interruptedRoot,"EmbeddedServer/Saves/profiles/"+id()+".creating/saves");partial.mkdirs();
        Files.writeString(new File(partial,"players.json").toPath(),"[]");SharedWorkspace interrupted=new SharedWorkspace(interruptedRoot,null);
        interrupted.importProfile(archive,"重新导入",id());check(interrupted.list().getJSONArray("profiles").length()==1&&partial.isDirectory(),"Interrupted uncommitted staging cannot block a fresh import or erase evidence");
        File transfer=new File(root,"transfer.zip");byte[] bytes=Files.readAllBytes(archive.toPath());String hash=SaveArchiveReader.hash(bytes);
        SaveArchiveReader.copyVerified(new ByteArrayInputStream(bytes),transfer,bytes.length,hash);check(Arrays.equals(bytes,Files.readAllBytes(transfer.toPath())),"Inbound transfer matches exact length and SHA-256");
        reject(()->SaveArchiveReader.copyVerified(new ByteArrayInputStream(bytes),transfer,bytes.length+1,hash),"Truncated inbound transfer rejects");check(!transfer.exists(),"Failed inbound transfer is removed");
        reject(()->SaveArchiveReader.copyVerified(new ByteArrayInputStream(bytes),transfer,bytes.length,"0".repeat(64)),"Tampered inbound transfer rejects");
        reject(()->files.importProfile(archive,"有效名称","../bad"),"Import request cannot select a filesystem path");
        reject(()->SaveArchiveReader.json("[1,]".getBytes()),"Malformed JSON is not accepted by lenient Android parser");
        check(!new File(root,"escape.json").exists(),"No archive path escapes workspace");
        JSONObject report=new JSONObject().put("passed",true).put("checks",checks).put("root",root.toString()).put("opaqueUInt64Preserved",true).put("combinedBundleSupported",true).put("receiptIdempotent",true);
        Files.writeString(Path.of("Verification/android-manager-contract/import-result.json"),report.toString(2));System.out.println("PASS save import contract: "+checks);
    }
}
