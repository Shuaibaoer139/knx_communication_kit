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
    static final String DIMMER_PROFILE="07B0/0337/30303030303030303330/0037FFFFFF01/0337F02301/FFFFFFFFFFFF";
    static final String DIMMER_V2_PROFILE=DIMMER_PROFILE.replace("0337F02301","0337F02302");
    interface Line {
        default String expected(){return PROFILE;}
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
        check(line.expected().equals(line.profile(address)),"WRONG_TARGET");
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
        String expected=line.expected();
        // F023 supports only the already addressed target. Never assign its IA.
        if(!PROFILE.equals(expected))check(expected.equals(current),"WRONG_TARGET");
        if(partial){
            check(expected.equals(current),"WRONG_TARGET");
            check(!line.mode(TARGET),"PROGRAM_ALREADY_ON");
            event("MATCH");return;
        }
        var pressed=unique(line);
        if(!PROFILE.equals(expected) && pressed!=null){
            check(TARGET.equals(pressed) && line.mode(TARGET),"PROGRAM_NOT_CONFIRMED");
            exitMode(line,TARGET);event("MODE_OFF");
        }else if(expected.equals(current) && pressed==null && !line.mode(TARGET)){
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
            check(PROFILE.equals(expected),"PROGRAM_NOT_CONFIRMED");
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
    // On GVS the USB send can return before the cEMI confirmation. Keep the
    // old connection's close and the next T_Connect on opposite sides of it.
    static final class CloseConfirmation implements tuwien.auto.calimero.link.NetworkLinkListener {
        private final IndividualAddress address;
        private final java.util.concurrent.CompletableFuture<Boolean> result=new java.util.concurrent.CompletableFuture<>();
        CloseConfirmation(IndividualAddress address){this.address=address;}
        public void confirmation(FrameEvent event){
            if(event.getFrame() instanceof tuwien.auto.calimero.cemi.CEMILData data)
                accept(data.getDestination(),data.getPayload(),data.isPositiveConfirmation());
        }
        void accept(KNXAddress dst,byte[] tpdu,boolean positive){
            if(address.equals(dst) && tpdu.length==1 && (tpdu[0]&255)==0x81)result.complete(positive);
        }
        void await(long timeoutMs){
            try{
                check(result.get(timeoutMs,java.util.concurrent.TimeUnit.MILLISECONDS),"DISCONNECT_NEGATIVE");
            }catch(InterruptedException interrupted){
                Thread.currentThread().interrupt();
                throw new CancellationException("interrupted waiting for disconnect");
            }catch(java.util.concurrent.TimeoutException timeout){
                throw new IllegalStateException("DISCONNECT_UNCONFIRMED "+address,timeout);
            }catch(java.util.concurrent.ExecutionException error){
                throw new IllegalStateException("DISCONNECT_ERROR",error);
            }
        }
    }

    static final class Session extends PirApplicationLoad.LinkBus {
        final KNXNetworkLinkUsb gvs;
        final IndividualAddress target;
        Session(ManagementClientImpl mc,PirApplicationLoad.Layout layout,KNXNetworkLinkUsb gvs,IndividualAddress address){
            super(mc,layout);this.gvs=gvs;target=address;
        }
        @Override Destination current(){
            if(d==null)d=mc.createDestination(target,true);
            return d;
        }
        @Override public void close(){
            if(d==null)return;
            if(gvs==null || d.getState()==Destination.State.Disconnected || d.getState()==Destination.State.Destroyed){
                super.close();return;
            }
            var confirm=new CloseConfirmation(target);
            gvs.addLinkListener(confirm);
            long start=System.nanoTime();
            try{
                super.close();
                confirm.await(1200);
                PirApplicationLoad.log("DISCONNECT_CONFIRMED "+target+" ms="+Duration.ofNanos(System.nanoTime()-start).toMillis());
            }finally{gvs.removeLinkListener(confirm);}
        }
    }
    static final class Live implements Line {
        final ManagementClientImpl mc;
        final PirApplicationLoad.Layout layout;
        Live(ManagementClientImpl mc){this(mc,PirApplicationLoad.Layout.PIR);}
        final KNXNetworkLinkUsb gvs;
        Live(ManagementClientImpl mc,PirApplicationLoad.Layout layout){this(mc,layout,null);}
        Live(ManagementClientImpl mc,PirApplicationLoad.Layout layout,KNXNetworkLinkUsb gvs){
            this.mc=mc;this.layout=layout;this.gvs=gvs;
        }
        Session session(IndividualAddress address){return new Session(mc,layout,gvs,address);}
        public String expected(){return switch(layout){case PIR->PROFILE; case F023->DIMMER_PROFILE; case F023_V2->DIMMER_V2_PROFILE;};}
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
            try(var connection=session(address)){
                var d=connection.current();
                String id=String.join("/",hex(dd),hex(mc.readProperty(d,0,12,1,1)),hex(mc.readProperty(d,0,15,1,1)),
                    hex(mc.readProperty(d,0,78,1,1)),hex(mc.readProperty(d,4,13,1,1)),hex(mc.readProperty(d,0,11,1,1)));
                if(!id.equals(expected()))return "OTHER";
                for(int i=1;i<=4;i++){
                    check(PirApplicationLoad.number(mc.readProperty(d,i,1,1,1))==PirApplicationLoad.TYPE[i] &&
                        PirApplicationLoad.number(mc.readProperty(d,i,7,1,1))==layout.base[i],"LAYOUT");
                }
                return id;
            }
        }
        public boolean mode(IndividualAddress address)throws Exception{
            return retryRead("MODE",()->readMode(address));
        }
        private boolean readMode(IndividualAddress address)throws Exception{
            try(var connection=session(address)){
                var d=connection.current();
                byte[] data=mc.readProperty(d,0,PropertyAccess.PID.PROGMODE,1,1);
                check(data.length==1 && (data[0]==0||data[0]==1),"BAD_PROGRAM_STATE");
                return data[0]==1;
            }
        }
        public void mode(IndividualAddress address,boolean value)throws Exception{
            try(var connection=session(address)){
                var d=connection.current();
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
        if(bus.layout()==PirApplicationLoad.Layout.PIR)PirApplicationLoad.checkOptionalPei(bus);
        else PirApplicationLoad.identity(bus);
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
    static void restartPartial(Live line)throws Exception{
        var mc=line.mc;
        event("PARTIAL_RESTART");
        PirApplicationLoad.requestRestart(mc);
        mc.responseTimeout(Duration.ofSeconds(1));
        try{
            awaitPartialRestart(()->{
                try(var bus=line.session(TARGET)){
                    return PirApplicationLoad.number(bus.prop(4,6))==1;
                }
            },Thread::sleep);
        }finally{mc.responseTimeout(Duration.ofSeconds(5));}
    }
    // Validate the exact active F023 layout before obtaining a USB handle.
    record Plan(byte[][] segments,String hashes){
        static int word(byte[] b,int start){return (b[start]&255)*256+(b[start+1]&255);}
        static boolean enabled(byte[] par,int co){
            if(co==1)return (par[0]&0xc0)!=0;
            if(co>45 && (par[0]&3)!=3)return false;
            int offset=68*((co-2)/11);
            int flags=par[offset+3]&255;
            if((flags&16)==0)return false;
            boolean normal=(flags&32)==0;
            return switch((co-2)%11){
                case 0->true;
                case 1->(flags&128)!=0;
                case 2,3->normal;
                case 4->(flags&64)!=0;
                case 5->!normal;
                case 6->normal && (par[offset+13]&8)!=0;
                case 7->normal && (par[offset+59]&32)!=0;
                case 8->normal && (par[offset+59]&160)==160;
                case 9->normal && (par[offset+62]&64)!=0;
                case 10->normal && (par[offset+62]&64)!=0 && (par[offset+61]&1)!=0;
                default->false;
            };
        }
        static byte[][] dimmer(byte[] par,byte[] data){
            boolean combined=par.length==547;
            int slots=combined?89:45;
            check((combined || par.length==275) && ((par[0]&63)==0x22 || combined && (par[0]&63)==0x23) &&
                (par[0]&192)!=192 &&
                word(par,1)>0 && data.length>=6+2*slots && data.length<=6+8*slots,"F023_LAYOUT");
            byte[][] s={null,null,null,null,par};
            int pos=0;
            for(int i=1;i<=3;i++){
                check(pos+2<=data.length,"F023_HEADER");
                int count=word(data,pos), end=pos+2+count*(i==2?4:2);
                check(count<=slots && end<=data.length && (i!=3 || count==slots),"F023_LENGTH");
                s[i]=Arrays.copyOfRange(data,pos,end);pos=end;
            }
            check(pos==data.length,"F023_TRAILING");
            int prior=0;
            for(int k=2;k<s[1].length;k+=2){
                int ga=word(s[1],k);check(ga>prior,"F023_GA");prior=ga;
            }
            var links=new HashSet<Integer>();
            var groups=new HashMap<Integer,Integer>();
            boolean[] bound=new boolean[slots+1];
            int[] dpts={1001,1001,3007,5001,5001,1001,18001,1022,1022,1022,1022};
            for(int k=2;k<s[2].length;k+=4){
                int ga=word(s[2],k),co=word(s[2],k+2);
                check(ga>=1 && ga<=word(s[1],0) && co>=1 && co<=slots && enabled(par,co)
                    && links.add(ga*65536+co),"F023_BINDING");
                int dpt=co==1?1001:dpts[(co-2)%11];
                check(groups.getOrDefault(ga,dpt)==dpt,"F023_DPT");
                groups.put(ga,dpt);bound[co]=true;
            }
            check(groups.size()==word(s[1],0),"F023_UNUSED_GA");
            for(int co=1;co<=slots;co++){
                int kind=co==1?-1:(co-2)%11;
                int flags=kind==-1 || kind==1 || kind==4 ? 79:23;
                int size=kind==2?3:kind==3 || kind==4 || kind==6?7:0;
                int expected=enabled(par,co)?((bound[co]?flags:flags&~4)<<8)|size:0;
                check(word(s[3],co*2)==expected,"F023_COT "+co);
            }
            return s;
        }
        static Plan load(Path path,boolean dim)throws Exception{
            if(!dim){
                var config=PirProjectLoad.Config.load(path);
                PirProjectLoad.validatePair(config,config);
                return new Plan(config.segments(),config.hashes());
            }
            Path p=path.resolve("parameters.bin"),t=path.resolve("bindings.bin");
            check((Files.size(p)==275 || Files.size(p)==547) && Files.size(t)<=718,"F023_LENGTH");
            var par=Files.readAllBytes(p);var tables=Files.readAllBytes(t);
            String hashes=PirApplicationLoad.hash(par)+" "+PirApplicationLoad.hash(tables);
            check(hashes.equals(Files.readString(path.resolve("digest.txt")).trim()),"DAMAGED_INPUT");
            return new Plan(dimmer(par,tables),hashes);
        }
    }
    public static void main(String[] args)throws Exception{
        boolean verify=args.length==4 && args[3].equals("--verify");
        check((args.length==3 || verify) && Set.of("full","partial","f023-full","f023-partial").contains(args[0]) && args[1].equals("1.1.1"),"INVALID_TARGET");
        var dir=Path.of(args[2]);
        var cancelFile=Path.of(dir+".cancel");
        Runnable cancel=()->{if(Files.exists(cancelFile))throw new CancellationException("cancel requested");};
        boolean partial=args[0].endsWith("partial");
        boolean dim=args[0].startsWith("f023-");

        Path plan=Path.of(dir+".plan");
        var target=Plan.load(plan.resolve("target"),dim);
        var previous=partial?Plan.load(plan.resolve("expected"),dim):null;
        var layout=!dim?PirApplicationLoad.Layout.PIR:target.segments()[4].length==547?
            PirApplicationLoad.Layout.F023_V2:PirApplicationLoad.Layout.F023;
        if(partial && dim)check(previous.segments()[4].length==target.segments()[4].length,"F023_LAYOUT");
        Files.createDirectory(dir);
        String selector=KitUsb.configured();
        var usb=KitUsb.discover(selector);
        try(var link=KitUsb.open(usb,PirCycleTrial.TOOL,selector);
            var mc=new ManagementClientImpl(link)){
            mc.responseTimeout(Duration.ofSeconds(5));
            var line=new Live(mc,layout,KitUsb.GVS.equals(KitUsb.id(usb))?link:null);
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
            try(var bus=line.session(TARGET)){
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
                if(partial)restartPartial(line);
                else{
                    event("RESTART");
                    PirApplicationLoad.restart(mc);
                }
            }
            checkpoint.run();
            // A no-op already matched every control record on the open link.
            if(changed || verify){
                event("FINAL");
                try(var bus=line.session(TARGET)){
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
                String id;
                if(dim){
                    requireTarget(line,TARGET);
                    id="1.1.1|07B0|0337|0|"+line.expected();
                }else{
                    String detail=PirParameters.identify(mc);
                    check(detail.startsWith(PirCycleTrial.BASE.split("[|]ga=")[0]),"IDENTITY_CHANGED");
                    id=PirParameters.identity(detail);
                }
                Files.writeString(dir.resolve("verified.identity"),id,StandardOpenOption.CREATE_NEW);
            }
            Files.writeString(dir.resolve("finished"),(changed?(verify?"VERIFIED ":"COMMITTED "):"NO_CHANGE ")+target.hashes(),StandardOpenOption.CREATE_NEW);
            PirApplicationLoad.log(!changed?"NO_CHANGES_VERIFIED":partial?"PARTIAL_DOWNLOAD_PASS":"FULL_RELOAD_PASS");
            }finally{link.removeLinkListener(listener);}
        }
    }
}
