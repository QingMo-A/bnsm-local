import local.bnsm.bridge.*;
import java.io.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.util.*;
import java.util.zip.*;
import org.json.*;

/** Packages an actual full-host snapshot, not a fabricated ZIP or Android UI stub. */
public final class AndroidConsoleExportContract {
    static int checks;
    static void check(boolean value,String message)throws Exception{if(!value)throw new Exception(message);checks++;}
    interface Action{void run()throws Exception;}
    static void reject(Action action,String message)throws Exception{try{action.run();}catch(IOException e){checks++;return;}throw new Exception(message);}
    public static void main(String[] args)throws Exception{
        JSONObject core=new JSONObject(Files.readString(Path.of("Verification/android-manager-contract/csharp-result.json")));
        File snapshot=new File(core.getString("supportExport")),files=new File(core.getString("hostFiles"));
        SharedWorkspace workspace=new SharedWorkspace(files,new File(files,"external"));
        byte[] original=Files.readAllBytes(snapshot.toPath());File combined;
        try(SharedWorkspace.Lease lease=workspace.acquire()){
            combined=workspace.bundle(snapshot,"Actual full-host snapshot","");
            check(workspace.list().getBoolean("gameRunning"),"Packaging an immutable game snapshot does not release the native game lease");
        }
        JSONObject info=SharedWorkspace.bundleInfo(combined);
        check(info.getBoolean("saveFilesIncluded")&&info.getString("saveArchive").equals("save.bnsm-save.zip"),"Result describes the actual nested save entry");
        check(info.getLong("saveBytes")==original.length&&info.getString("saveSha256").equals(SaveArchiveReader.hash(original)),"Feedback binds save length and SHA-256 to the captured file");
        check(info.getJSONObject("exportPerformance").getLong("saveValidationMs")>=0&&info.getJSONObject("exportPerformance").getLong("bundleWriteMs")>=0,"Combined export includes measured validation and packaging stages");
        try(ZipFile zip=new ZipFile(combined)){
            check(Arrays.equals(original,zip.getInputStream(zip.getEntry("save.bnsm-save.zip")).readAllBytes()),"Combined bundle retains the exact full-host snapshot bytes");
            check(zip.getEntry("save.bnsm-save.zip").getMethod()==ZipEntry.STORED,"Combined export does not recompress the original ZIP snapshot");
            check(new String(zip.getInputStream(zip.getEntry("说明.txt")).readAllBytes(),StandardCharsets.UTF_8).contains("save.bnsm-save.zip"),"Visible instructions locate the inner save and explain direct manager import");
        }
        Map<String,byte[]> captured=SaveArchiveReader.read(snapshot),restored=SaveArchiveReader.read(combined);
        check(captured.keySet().equals(restored.keySet())&&captured.keySet().stream().allMatch(n->Arrays.equals(captured.get(n),restored.get(n))),"Combined export restores every original player/resident file without numeric rewriting");
        File logs=workspace.bundle(null,"startup failure","fixture: initialization failed");
        JSONObject empty=SharedWorkspace.bundleInfo(logs);
        check(!empty.getBoolean("saveFilesIncluded")&&empty.getString("saveOmissionReason").equals("fixture: initialization failed"),"Logs-only export records its exact omission reason");
        int count=workspace.exports().length();
        reject(()->workspace.bundle(new File(files,"missing.bnsm-save.zip"),"missing snapshot"),"Missing snapshot cannot be silently downgraded to logs");
        File damaged=new File(files,"damaged.bnsm-save.zip");Files.writeString(damaged.toPath(),"not a save");
        reject(()->workspace.bundle(damaged,"damaged snapshot"),"Damaged snapshot cannot be published as a combined backup");
        check(workspace.exports().length()==count,"Rejected snapshots publish no misleading completed ZIPs");
        File mismatch=new File(files,"lying.zip");try(ZipOutputStream out=new ZipOutputStream(new FileOutputStream(mismatch))){out.putNextEntry(new ZipEntry("diagnostics.json"));out.write("{\"saveFilesIncluded\":true}".getBytes(StandardCharsets.UTF_8));out.closeEntry();}
        reject(()->SharedWorkspace.bundleInfo(mismatch),"Result reader rejects a metadata claim without an actual save entry");
        JSONObject proof=new JSONObject().put("passed",true).put("checks",checks).put("coreSha256",core.getString("coreSha256")).put("combined",combined.toString()).put("savedBytes",original.length).put("saveSha256",SaveArchiveReader.hash(original)).put("phoneUsed",false);
        Files.writeString(Path.of("Verification/android-manager-contract/console-export-result.json"),proof.toString(2));
        System.out.println("PASS console export contract: "+checks);
    }
}
