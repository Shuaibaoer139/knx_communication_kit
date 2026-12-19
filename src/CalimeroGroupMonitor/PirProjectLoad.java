import java.nio.file.*;
import java.time.*;
import java.util.*;
import java.util.concurrent.CancellationException;
import tuwien.auto.calimero.*;
import tuwien.auto.calimero.link.KNXNetworkLinkUsb;
import tuwien.auto.calimero.link.medium.TPSettings;
import tuwien.auto.calimero.mgmt.*;
import tuwien.auto.calimero.serial.usb.UsbConnectionFactory;

/** A project contains a pinned expected device image and a separately compiled target. */
public final class PirProjectLoad {
    record Config(byte[] parameters,byte[] tables) {
        Config {
            PirApplicationLoad.image(parameters,tables);
            check((parameters[0]&255)<=15 && (parameters[1]&255)<=240,"PIR_PARAMETER_RANGE");
        }
        byte[][] segments(){return PirApplicationLoad.image(parameters,tables);}
        int cycle(){return parameters[1]&255;}
        int group(){return new PirTableUpdate.Image(tables).firstGroup;}
        String hashes()throws Exception{return PirApplicationLoad.hash(parameters)+" "+PirApplicationLoad.hash(tables);}
        void save(Path dir)throws Exception {
            Files.createDirectory(dir);
            Files.write(dir.resolve("parameters.bin"),parameters,StandardOpenOption.CREATE_NEW);
            Files.write(dir.resolve("bindings.bin"),tables,StandardOpenOption.CREATE_NEW);
            Files.writeString(dir.resolve("digest.txt"),hashes(),StandardOpenOption.CREATE_NEW);
        }
        static Config load(Path dir)throws Exception {
            Path par=dir.resolve("parameters.bin"), tab=dir.resolve("bindings.bin");
            check(Files.size(par)==4096 && Files.size(tab)<=4758,"LENGTH");
            var data=new Config(Files.readAllBytes(par),Files.readAllBytes(tab));
            check(data.hashes().equals(Files.readString(dir.resolve("digest.txt")).trim()),"DAMAGED_INPUT");
            return data;
        }
        boolean same(Config other){return Arrays.equals(parameters,other.parameters) && Arrays.equals(tables,other.tables);}
    }
    static void check(boolean ok,String error){PirApplicationLoad.check(ok,error);}
    static void log(String message){PirApplicationLoad.log(message);}
    static void validatePair(Config old,Config next){
        var a=old.segments();var b=next.segments();
        check(a[3].length==554 && b[3].length==554,"BAD_OBJECT_LAYOUT");
        check(next.cycle()==0 || next.group()>0,"MISSING_HEARTBEAT_GROUP");
        for(int i=2;i<b[3].length;i+=2)
            check((b[3][i+1]&255)<=20,"OBJECT_SIZE_UNSUPPORTED");
    }
    static void preflight(ManagementClientImpl mc,Path dir,Config before,Config target,boolean partial)throws Exception {
        String id=PirParameters.identify(mc);
        check(id.startsWith(PirCycleTrial.BASE.split("[|]ga=")[0]),"DEVICE_ID_CHANGED");
        check(id.contains("|params="+PirApplicationLoad.HEX.formatHex(before.parameters,0,12)),"STALE_PARAMETER_HEAD");
        byte[] par=PirParameters.capture(mc,id);
        byte[] tables=PirParameters.tables(mc);
        var live=new Config(par,tables);
        check(before.same(live),"STALE_BASELINE");
        check(id.equals(PirParameters.identify(mc)),"CHANGED_TARGET");
        Files.writeString(dir.resolve("device.txt"),id,StandardOpenOption.CREATE_NEW);
        live.save(dir.resolve("original"));
        target.save(dir.resolve("target"));
        try(var bus=new PirApplicationLoad.LinkBus(mc)){
            PirApplicationLoad.identity(bus);
            for(int i=1;i<=4;i++){
                byte[] mcb=bus.prop(i,27);
                check(mcb.length==8 && PirApplicationLoad.number(bus.prop(i,5))==1,"BAD_STATE "+i);
                Files.write(dir.resolve("mcb"+i+".bin"),mcb,StandardOpenOption.CREATE_NEW);
                boolean matching=Arrays.equals(PirApplicationLoad.control(live.segments()[i]),mcb);
                log("SOURCE_MCB "+i+" "+PirApplicationLoad.HEX.formatHex(mcb)+" valid="+matching);
                check(matching || partial,"STALE_MCB "+i);
            }
            check(PirApplicationLoad.number(bus.prop(4,6))==1,"NOT_RUNNING");
            // Preserve bytes used by a larger staged table even if the original length was smaller.
            for(int i=1;i<=2;i++){
                int length=Math.max(before.segments()[i].length,target.segments()[i].length);
                byte[] saved=PirApplicationLoad.readAll(bus,i,length);
                check(Arrays.equals(Arrays.copyOf(saved,before.segments()[i].length),before.segments()[i]),"TABLE_CHANGED");
                Files.write(dir.resolve("span"+i+".bin"),saved,StandardOpenOption.CREATE_NEW);
            }
        }
        check(before.same(Config.load(dir.resolve("original"))) && target.same(Config.load(dir.resolve("target"))),"BACKUP");
        log("PREFLIGHT_PASS "+live.hashes());
    }
    static void program(ManagementClientImpl mc,Path dir,Config desired,Runnable checkpoint,boolean restoring)throws Exception {
        try(var bus=new PirApplicationLoad.LinkBus(mc)){
            PirApplicationLoad.program(bus,desired.segments(),checkpoint);
        }
        if(restoring) {
            // Bytes beyond the active table length are not part of the segment CRC.
            try(var bus=new PirApplicationLoad.LinkBus(mc)){
                for(int i=1;i<=2;i++){
                    byte[] tail=Files.readAllBytes(dir.resolve("span"+i+".bin"));
                    check(tail.length<= (i==1?1402:2802) && tail.length>=desired.segments()[i].length,"SPAN_LENGTH");
                    for(int at=desired.segments()[i].length;at<tail.length;at+=12)
                        bus.write(i,at,Arrays.copyOfRange(tail,at,Math.min(tail.length,at+12)));
                    check(Arrays.equals(tail,PirApplicationLoad.readAll(bus,i,tail.length)),"SPAN_VERIFY");
                }
            }
        }
        finish(mc,dir,desired,checkpoint,restoring);
    }
    static void finish(ManagementClientImpl mc,Path dir,Config desired,Runnable checkpoint,boolean restoring)throws Exception {
        checkpoint.run();
        PirApplicationLoad.restart(mc);
        String id=PirParameters.identify(mc);
        check(id.startsWith(PirCycleTrial.BASE.split("[|]ga=")[0]),"IDENTITY_CHANGED");
        try(var bus=new PirApplicationLoad.LinkBus(mc)){
            Path proof=Files.createTempDirectory(dir,restoring?"restored-":"readback-");
            PirApplicationLoad.verify(bus,desired.segments(),"RECONNECTED",proof);
            check(PirApplicationLoad.number(bus.prop(4,6))==1,"NOT_RUNNING");
        }
        checkpoint.run();
        if(!restoring)Files.writeString(dir.resolve("verified.identity"),PirParameters.identity(id),StandardOpenOption.CREATE_NEW);
        log("MEMORY_AND_STATE_PASS "+desired.hashes());
        if(desired.group()!=0 && (desired.cycle()==15||desired.cycle()==30)) {
            PirCycleTrial.observe(desired.cycle(),desired.group());
            log("TIMING_PASS");
        } else log("TIMING_NOT_TESTED cycle="+desired.cycle());
    }
    static void run(ManagementClientImpl mc,KNXNetworkLinkUsb link,Path dir,String mode)throws Exception {
        Path staged=dir.resolveSibling(dir.getFileName()+".plan");
        Path stop=dir.resolveSibling(dir.getFileName()+".cancel");
        Path original=dir.resolve("original"),finished=dir.resolve("finished"),started=dir.resolve("started");
        Runnable cancel=()->{if(Files.exists(stop))throw new CancellationException("cancel requested");};
        if(mode.equals("recover")) {
            check(Files.exists(started) && !Files.exists(finished),"NOT_PENDING");
            check(Files.readString(dir.resolve("device.txt")).startsWith(PirCycleTrial.BASE.split("[|]ga=")[0]),"RECOVERY_PROFILE");
            var before=Config.load(original);
            check(Files.readString(started).length()>0,"INCOMPLETE_MARKER");
            if(Files.exists(dir.resolve("preflight.sha256"))) {
                check(Files.readString(dir.resolve("preflight.sha256")).equals(before.hashes()),"BACKUP_CHANGED");
            }
            try(var bus=new PirApplicationLoad.LinkBus(mc)){
                PirApplicationLoad.identity(bus);
                for(int i=1;i<=2;i++){
                    byte[] saved=Files.readAllBytes(dir.resolve("span"+i+".bin"));
                    byte[] active=before.segments()[i];
                    check(saved.length>=active.length && saved.length<=(i==1?1402:2802)
                        && Arrays.equals(saved,0,active.length,active,0,active.length),"CORRUPT_TABLE_BACKUP");
                }
                if(Files.exists(dir.resolve("unloaded")) && !Files.exists(dir.resolve("recovering"))){
                    for(int i=1;i<=4;i++)check(PirApplicationLoad.number(bus.prop(i,5))==0,"NO_LONGER_UNLOADED");
                }
            }
            Files.writeString(dir.resolve("recovering"),Instant.now().toString());
            PirCycleTrial.listen(link,before.group());
            program(mc,dir,before,()->{},true);
            Files.writeString(finished,"RECOVERED",StandardOpenOption.CREATE_NEW);
            log("RECOVERY_PASS");return;
        }
        Config before=Config.load(staged.resolve("expected")), target=Config.load(staged.resolve("target"));
        boolean unload=mode.equals("unload"), partial=mode.equals("partial");
        if(unload)check(before.same(target),"UNLOAD_EXPECTS_UNEDITED_SNAPSHOT");
        else validatePair(before,target);
        Files.createDirectory(dir);
        cancel.run();
        preflight(mc,dir,before,target,partial);
        Files.writeString(dir.resolve("preflight.sha256"),before.hashes(),StandardOpenOption.CREATE_NEW);
        Set<Integer> selected=Set.of();
        if(partial){
            try(var bus=new PirApplicationLoad.LinkBus(mc)){
                selected=PirPartial.select(bus,before.segments(),target.segments());
            }
            if(selected.isEmpty()){
                Files.writeString(finished,"NO_CHANGE "+before.hashes(),StandardOpenOption.CREATE_NEW);
                log("NO_CHANGES_VERIFIED");return;
            }
        }
        cancel.run();
        PirCycleTrial.listen(link,target.group());
        if(!partial)Files.writeString(started,Instant.now().toString(),StandardOpenOption.CREATE_NEW);
        try {
            if(unload) {
                try(var bus=new PirApplicationLoad.LinkBus(mc)){
                    PirApplicationLoad.unload(bus,cancel,Set.of(1,2,3,4));
                    cancel.run();
                    int run=PirApplicationLoad.number(bus.prop(4,6));
                    check(run!=1,"UNLOAD_RUN_STATE");
                    log("UNLOAD_RUN_STATE "+run);
                }
                try(var bus=new PirApplicationLoad.LinkBus(mc)){
                    PirApplicationLoad.identity(bus);
                    for(int i=1;i<=4;i++)check(PirApplicationLoad.number(bus.prop(i,5))==0,"UNLOAD_RECHECK "+i);
                }
                cancel.run();
                Files.writeString(dir.resolve("unloaded"),Instant.now().toString(),StandardOpenOption.CREATE_NEW);
                log("UNLOAD_PASS");return;
            } else if(partial){
                try(var bus=new PirApplicationLoad.LinkBus(mc)){
                    byte[][] spans=PirPartial.prepare(bus,before.segments(),target.segments(),selected,dir);
                    PirPartial.apply(bus,spans,target.segments(),selected,cancel,()->{
                        cancel.run();
                        Files.writeString(started,Instant.now().toString(),StandardOpenOption.CREATE_NEW);
                    });
                }
                finish(mc,dir,target,cancel,false);
            } else program(mc,dir,target,cancel,false);
            cancel.run();
            Files.writeString(finished,"VERIFIED "+target.hashes(),StandardOpenOption.CREATE_NEW);
            log(partial?"PARTIAL_DOWNLOAD_PASS":"FULL_RELOAD_PASS");
        } catch(CancellationException stopRequested) {
            if(!Files.exists(started)){
                log("CANCELLED_BEFORE_WRITE");
                Files.writeString(finished,"CANCELLED_BEFORE_WRITE",StandardOpenOption.CREATE_NEW);
                return;
            }
            log("CANCEL_RESTORING");
            PirCycleTrial.hits.clear();
            if(before.group()!=target.group()) PirCycleTrial.listen(link,before.group());
            program(mc,dir,before,()->{},true);
            Files.writeString(finished,"CANCELLED_AND_RESTORED",StandardOpenOption.CREATE_NEW);
            log("CANCELLED_AND_RESTORED");
        }
    }
    public static void main(String[] args)throws Exception {
        check(args.length==2 && Set.of("download","recover","unload","partial").contains(args[0]),"MODE");
        try(var link=KitUsb.open(PirCycleTrial.TOOL);var mc=new ManagementClientImpl(link)){
            mc.responseTimeout(Duration.ofSeconds(5));
            run(mc,link,Path.of(args[1]),args[0]);
        }
    }
}
