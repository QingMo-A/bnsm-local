import local.bnsm.bridge.SharedWorkspace;
import java.io.*;
import java.nio.file.*;
import org.json.*;

/** Exercise the same bridge against a fully populated original server save. */
public class AndroidBotStartupContract {
    public static void main(String[] args)throws Exception {
        JSONObject info=new JSONObject(Files.readString(Path.of(args[0])));File files=new File(info.getString("files"));String id=info.getString("id");
        Path world=Path.of(info.getString("directory"),"bot-world.json");String before=Files.readString(world);
        SharedWorkspace bridge=new SharedWorkspace(files,new File(files,"external"));
        bridge.queueBots("botGenerate",new JSONObject().put("profileId",id).put("strength","mixed").toString());
        String after=Files.readString(world);int start=before.indexOf("\"ManagementRequests\":[]")+21;
        if(start<21||!after.startsWith(before.substring(0,start))||!after.endsWith(before.substring(start+2)))throw new Exception("The opaque world changed outside its pending request property");
        JSONObject legacy=new JSONObject(before);legacy.put("ManagementRequests",new JSONObject(after).getJSONArray("ManagementRequests"));
        String damaged=legacy.toString();if(damaged.contains("\"TutorialStatus\":18446744073709551615"))throw new Exception("Expected Android floating point reproduction");
        Files.writeString(new File(files,"legacy-corrupted-world.json").toPath(),damaged);
        File exported=bridge.exportProfile(id);Files.writeString(new File(files,"queued-export-path.txt").toPath(),exported.toString());
        File importedFiles=new File(files,"manager-import-target");SharedWorkspace target=new SharedWorkspace(importedFiles,new File(importedFiles,"external"));
        String importedId=target.importProfile(exported,"完整进度导入","f13e0d1099794c4a966789107342e25d").getString("id");
        File importedDirectory=new File(importedFiles,"EmbeddedServer/Saves/profiles/"+importedId+"/saves");
        if(!Files.readString(new File(importedDirectory,"bot-world.json").toPath()).equals(after))throw new Exception("Import rewrote resident data");
        Files.writeString(new File(files,"manager-import-info.json").toPath(),new JSONObject().put("files",importedFiles.getAbsolutePath()).put("directory",importedDirectory.getAbsolutePath()).toString());
        System.out.println("PASS AOSP queue on a populated native roster; legacy corruption reproduced separately");
    }
}
