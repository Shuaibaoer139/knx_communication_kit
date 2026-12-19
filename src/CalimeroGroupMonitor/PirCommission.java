import java.io.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.time.Duration;
import java.util.*;
import java.util.concurrent.CancellationException;
import java.util.function.BooleanSupplier;
import tuwien.auto.calimero.*;
import tuwien.auto.calimero.link.KNXNetworkLinkUsb;
import tuwien.auto.calimero.link.medium.TPSettings;
import tuwien.auto.calimero.mgmt.*;
import tuwien.auto.calimero.serial.usb.UsbConnectionFactory;

/** One isolated PIR, one USB owner from identity check through the final application readback. */
public final class PirCommission {
    static final IndividualAddress TARGET=PirCycleTrial.TARGET;
    static final String PROFILE="07B0/0337/30303030303030303430/0037FFFFFF01/0337008100/FFFFFFFFFFFF";
    interface Line {
        String profile(IndividualAddress address)throws Exception; // null only when DD0 times out
        boolean mode(IndividualAddress address)throws Exception;
        void mode(IndividualAddress address,boolean on)throws Exception;
        IndividualAddress[] keys()throws Exception;
        void assign(IndividualAddress target)throws Exception;
        void pause()throws Exception;
    }
    static void check(boolean ok,String why){if(!ok)throw new IllegalStateException(why);}
    static void event(String text){
        PirApplicationLoad.log("STAGE "+text);
        System.out.println("COMMISSION|"+text);
        System.out.flush();
    }
    static void requireTarget(Line line,IndividualAddress address)throws Exception{
        check(PROFILE.equals(line.profile(address)),"WRONG_TARGET");
    }
    static IndividualAddress unique(Line line)throws Exception{
        var devices=line.keys();
        check(devices!=null && devices.length<=1,"MULTIPLE_PROGRAMMING");
        return devices.length==0?null:devices[0];
    }
    static void exitMode(Line line,IndividualAddress address)throws Exception{
        requireTarget(line,address);
        if(line.mode(address))line.mode(address,false);
        check(!line.mode(address),"PROGRAM_EXIT_FAILED");
    }
    static void select(Line line,boolean partial,Runnable cancel,BooleanSupplier waiting)throws Exception{
        cancel.run();
        String current=line.profile(TARGET);
        if(partial){
            check(PROFILE.equals(current),"WRONG_TARGET");
            check(!line.mode(TARGET),"PROGRAM_ALREADY_ON");
            event("MATCH");return;
        }
        var pressed=unique(line);
        if(PROFILE.equals(current) && pressed==null && !line.mode(TARGET)){
            // The profile contains an all-FF serial. The caller must confirm a one-device bench.
            requireTarget(line,TARGET);
            cancel.run();
            event("AUTO_ON");
            try{
                line.mode(TARGET,true);
                check(line.mode(TARGET) && TARGET.equals(unique(line)),"PROGRAM_NOT_CONFIRMED");
                requireTarget(line,TARGET);
            }finally{
                exitMode(line,TARGET);
                event("MODE_OFF");
            }
        }else{
            event(current!=null && !PROFILE.equals(current)?"OCCUPIED_WAIT":"WAIT_KEY");
            if(pressed!=null && !TARGET.equals(pressed)){
                event("RELEASE_KEY");
                while(pressed!=null && waiting.getAsBoolean()){
                    cancel.run();
                    line.pause();
                    pressed=unique(line);
                }
                check(pressed==null,"KEY_TIMEOUT");
                event("WAIT_KEY");
            }
            boolean done=false;
            while(waiting.getAsBoolean()){
                cancel.run();
                if(pressed==null)pressed=unique(line);
                if(pressed==null){line.pause();continue;}
                check(!pressed.equals(PirCycleTrial.TOOL) && (pressed.getRawAddress()&255)!=0,"INVALID_SOURCE");
                requireTarget(line,pressed);
                check(line.mode(pressed),"PROGRAM_NOT_CONFIRMED");
                if(!TARGET.equals(pressed)){
                    check(current==null,"TARGET_OCCUPIED");
                    check(line.profile(TARGET)==null,"TARGET_OCCUPIED");
                    check(pressed.equals(unique(line)),"KEY_CHANGED");
                    requireTarget(line,pressed);
                    check(line.profile(TARGET)==null,"TARGET_OCCUPIED");
                    check(pressed.equals(unique(line)),"KEY_CHANGED");
                    cancel.run();
                    event("ASSIGN|"+pressed+"|"+TARGET);
                    line.assign(TARGET);
                    requireTarget(line,TARGET);
                    check(line.profile(pressed)==null,"OLD_ADDRESS_STILL_PRESENT");
                }else check(TARGET.equals(unique(line)),"KEY_CHANGED");
                exitMode(line,TARGET);
                event("MODE_OFF");done=true;break;
            }
            check(done,"KEY_TIMEOUT");
        }
        cancel.run();
        check(unique(line)==null,"PROGRAM_STILL_ACTIVE");
        requireTarget(line,TARGET);
        check(!line.mode(TARGET),"PROGRAM_EXIT_FAILED");
        event("MATCH");
    }
    interface ReadOnly<T> { T run() throws Exception; }
    static <T> T retryRead(String step,ReadOnly<T> read)throws Exception{
        try{return read.run();}
        catch(KNXTimeoutException | KNXDisconnectException first){
            event("RETRY|"+step+"|"+first.getClass().getSimpleName());
            Thread.sleep(450);
            try{return read.run();}
            catch(KNXTimeoutException | KNXDisconnectException second){
                second.addSuppressed(first);
                throw new IllegalStateException("READ_TIMEOUT_"+step,second);
            }
        }
    }
    static final class Live implements Line {
        final ManagementClientImpl mc;
        Live(ManagementClientImpl mc){this.mc=mc;}
        String hex(byte[] b){return HexFormat.of().withUpperCase().formatHex(b);}
        public String profile(IndividualAddress address)throws Exception{
            return retryRead("PROFILE",()->readProfile(address));
        }
        private String readProfile(IndividualAddress address)throws Exception{
            byte[] dd;
            try(var d=mc.createDestination(address,false)){
                try{dd=mc.readDeviceDesc(d,0);}catch(KNXTimeoutException timeout){
                    // Only two unanswered descriptor requests can indicate an unassigned address.
                    Thread.sleep(300);
                    try{dd=mc.readDeviceDesc(d,0);}catch(KNXTimeoutException again){return null;}
                }
            }
            if(!hex(dd).equals("07B0"))return "OTHER";
            try(var d=mc.createDestination(address,true)){
                String id=String.join("/",hex(dd),hex(mc.readProperty(d,0,12,1,1)),hex(mc.readProperty(d,0,15,1,1)),
                    hex(mc.readProperty(d,0,78,1,1)),hex(mc.readProperty(d,4,13,1,1)),hex(mc.readProperty(d,0,11,1,1)));
                if(!id.equals(PROFILE))return "OTHER";
                for(int i=1;i<=4;i++){
                    check(PirApplicationLoad.number(mc.readProperty(d,i,1,1,1))==PirApplicationLoad.TYPE[i] &&
                        PirApplicationLoad.number(mc.readProperty(d,i,7,1,1))==PirApplicationLoad.BASE[i],"LAYOUT");
                }
                return id;
            }
        }
        public boolean mode(IndividualAddress address)throws Exception{
            return retryRead("MODE",()->readMode(address));
        }
        private boolean readMode(IndividualAddress address)throws Exception{
            try(var d=mc.createDestination(address,true)){
                byte[] data=mc.readProperty(d,0,PropertyAccess.PID.PROGMODE,1,1);
                check(data.length==1 && (data[0]==0||data[0]==1),"BAD_PROGRAM_STATE");
                return data[0]==1;
            }
        }
        public void mode(IndividualAddress address,boolean value)throws Exception{
            try(var d=mc.createDestination(address,true)){
                mc.writeProperty(d,0,PropertyAccess.PID.PROGMODE,1,1,new byte[]{(byte)(value?1:0)});
                Thread.sleep(250);
            }
        }
        public IndividualAddress[] keys()throws Exception{
            try{return mc.readAddress(false);}
            catch(KNXTimeoutException empty){return new IndividualAddress[0];}
        }
        public void assign(IndividualAddress target)throws Exception{mc.writeAddress(target);Thread.sleep(1800);}
        public void pause()throws Exception{Thread.sleep(250);}
    }
    // A complete project is authoritative for a full download. Only a partial
    // download needs a baseline, and its control records must match the device.
    static void checkRecords(PirApplicationLoad.Bus bus,byte[][] expected)throws Exception{
        for(int i=1;i<=4;i++){
            check(PirApplicationLoad.number(bus.prop(i,5))==1,"BAD_STATE "+i);
            if(expected!=null)check(Arrays.equals(bus.prop(i,27),PirApplicationLoad.control(expected[i])),"STALE_MCB "+i);
        }
        check(PirApplicationLoad.number(bus.prop(4,6))==1,"NOT_RUNNING");
    }
    static boolean transfer(PirApplicationLoad.Bus bus,byte[][] previous,byte[][] target,
                            Runnable cancel,PirApplicationLoad.BeforeUnload commit)throws Exception{
        cancel.run();
        // select() already confirmed the DD0, serial, product, application, all
        // four pointers and programming mode. Unload rechecks identity at commit.
        if(previous==null){
            PirApplicationLoad.identity(bus);
            checkRecords(bus,null);
            cancel.run();commit.start();
            PirApplicationLoad.program(bus,target,()->{},false);
            return true;
        }
        PirApplicationLoad.checkOptionalPei(bus);
        event("COMPARE");
        var ids=new LinkedHashSet<Integer>();
        var spans=new byte[5][];
        for(int i=1;i<=4;i++){
            cancel.run();
            if(Arrays.equals(previous[i],target[i])){spans[i]=previous[i];continue;}
            if(i==4)ids.add(4);else ids.addAll(List.of(1,2,3));
            spans[i]=PirPartial.compareSpan(bus,i,previous[i],target[i],cancel);
        }
        // Check all four records once, as close as possible to the first mutation.
        if(ids.isEmpty()){
            event("CRC");
            checkRecords(bus,previous);
            return false;
        }
        event("SEGMENTS|"+ids.size());
        cancel.run();
        PirPartial.apply(bus,spans,target,ids,cancel,()->{
            event("CRC");
            checkRecords(bus,previous);
            cancel.run();commit.start();
        },true);
        return true;
    }
    interface Pause { void sleep(long millis)throws Exception; }
    static void awaitPartialRestart(ReadOnly<Boolean> ready,Pause pause)throws Exception{
        // The PIR contract allows the first probe after 3 s. Fall back to the
        // original 9 s window on a slow boot; final identity, run state and CRC
        // checks remain mandatory. Never replay the restart or any write.
        pause.sleep(3000);
        long start=System.nanoTime();
        try{
            if(ready.run())return;
        }catch(KNXTimeoutException | KNXDisconnectException notReady){
            PirApplicationLoad.log("RESTART_PROBE "+notReady.getClass().getSimpleName());
        }
        event("WAIT_READY");
        long left=6000-Duration.ofNanos(System.nanoTime()-start).toMillis();
        if(left>0)pause.sleep(left);
    }
    static void restartPartial(ManagementClientImpl mc)throws Exception{
        event("PARTIAL_RESTART");
        PirApplicationLoad.requestRestart(mc);
        mc.responseTimeout(Duration.ofSeconds(1));
        try{
            awaitPartialRestart(()->{
                try(var bus=new PirApplicationLoad.LinkBus(mc)){
                    return PirApplicationLoad.number(bus.prop(4,6))==1;
                }
            },Thread::sleep);
        }finally{mc.responseTimeout(Duration.ofSeconds(5));}
    }
    public static void main(String[] args)throws Exception{
        boolean verify=args.length==4 && args[3].equals("--verify");
        check((args.length==3 || verify) && Set.of("full","partial").contains(args[0]) && args[1].equals("1.1.1"),"INVALID_TARGET");
        var dir=Path.of(args[2]);
        var cancelFile=Path.of(dir+".cancel");
        Runnable cancel=()->{if(Files.exists(cancelFile))throw new CancellationException("cancel requested");};
        boolean partial=args[0].equals("partial");
        Path plan=Path.of(dir+".plan");
        var target=PirProjectLoad.Config.load(plan.resolve("target"));
        var previous=partial?PirProjectLoad.Config.load(plan.resolve("expected")):null;
        PirProjectLoad.validatePair(partial?previous:target,target);
        Files.createDirectory(dir);
        try(var link=KitUsb.open(PirCycleTrial.TOOL);
            var mc=new ManagementClientImpl(link)){
            mc.responseTimeout(Duration.ofSeconds(5));
            var line=new Live(mc);
            // Commissioning owns the only USB link. Forward its real frames to the workspace.
            var listener=GroupOnce.monitor(new PrintWriter(System.out,true,StandardCharsets.UTF_8),true);
            link.addLinkListener(listener);
            try{
            event("CHECK");
            long deadline=System.nanoTime()+Duration.ofSeconds(100).toNanos();
            select(line,partial,cancel,()->System.nanoTime()<deadline);
            cancel.run();
            boolean[] committed={false};
            Runnable checkpoint=()->{if(!committed[0])cancel.run();};
            boolean changed;
            try(var bus=new PirApplicationLoad.LinkBus(mc)){
                changed=transfer(bus,partial?previous.segments():null,target.segments(),checkpoint,()->{
                    event("COMMIT");
                    long waiting=System.nanoTime();
                    var input=new BufferedReader(new InputStreamReader(System.in,StandardCharsets.UTF_8));
                    check("GO".equals(input.readLine()),"PLAN_ABORTED");
                    cancel.run();
                    Files.writeString(dir.resolve("started"),java.time.Instant.now().toString(),StandardOpenOption.CREATE_NEW);
                    PirApplicationLoad.log("COMMIT_READY ms="+Duration.ofNanos(System.nanoTime()-waiting).toMillis());
                    committed[0]=true;
                });
            }
            if(changed){
                if(partial)restartPartial(mc);
                else{
                    event("RESTART");
                    PirApplicationLoad.restart(mc);
                }
            }
            checkpoint.run();
            // A no-op already matched every control record on the open link.
            if(changed || verify){
                event("FINAL");
                try(var bus=new PirApplicationLoad.LinkBus(mc)){
                    PirApplicationLoad.identity(bus);
                    try{checkRecords(bus,target.segments());}
                    catch(IllegalStateException mismatch){throw new IllegalStateException("FINAL_MISMATCH",mismatch);}
                    if(verify){
                        event("VERIFY");
                        PirApplicationLoad.verify(bus,target.segments(),"READBACK");
                    }
                }
            }
            if(verify){
                String id=PirParameters.identify(mc);
                check(id.startsWith(PirCycleTrial.BASE.split("[|]ga=")[0]),"IDENTITY_CHANGED");
                Files.writeString(dir.resolve("verified.identity"),PirParameters.identity(id),StandardOpenOption.CREATE_NEW);
            }
            Files.writeString(dir.resolve("finished"),(changed?(verify?"VERIFIED ":"COMMITTED "):"NO_CHANGE ")+target.hashes(),StandardOpenOption.CREATE_NEW);
            PirApplicationLoad.log(!changed?"NO_CHANGES_VERIFIED":partial?"PARTIAL_DOWNLOAD_PASS":"FULL_RELOAD_PASS");
            }finally{link.removeLinkListener(listener);}
        }
    }
}
