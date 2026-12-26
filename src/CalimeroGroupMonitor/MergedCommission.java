import java.io.*;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.time.Duration;
import java.util.*;
import java.util.concurrent.CancellationException;
import tuwien.auto.calimero.*;
import tuwien.auto.calimero.mgmt.*;

/** Non-secure, already addressed devices. A product definition alone never grants bus access. */
public final class MergedCommission {
    record Profile(String app,String hardware,String order,int addresses,int associations,int objects,
                   int bytes,String deviceCheck,int fill,int[] approvedStarts) {
        SystemBLayout.Definition definition(){
            return new SystemBLayout.Definition(app,addresses,associations,objects,bytes);
        }
        int length(int i){return definition().length(i);}
    }
    static final Profile SENSOR=new Profile("008500B310","00435300B301","1CSMSI24FA",700,700,444,6144,"00B310",255,
        new int[]{0,0x2000,0x257a,0x306c,0x375e});
    static final HexFormat HEX=HexFormat.of().withUpperCase();
    static void require(boolean b,String msg){PirApplicationLoad.check(b,msg);}
    static int word(byte[] b,int i){return (b[i]&255)*256+(b[i+1]&255);}
    // The tested 0085 stack uses a different PID 27 layout/CRC seed from the 0337 stack.
    static byte[] control(byte[] data){
        int c=0xffff;
        for(byte x:data){
            c^=(x&255)<<8;
            for(int j=0;j<8;j++)c=((c<<1)^((c&32768)==0?0:0x1021))&65535;
        }
        return ByteBuffer.allocate(8).putInt(data.length).putShort((short)0x32).putShort((short)c).array();
    }
    record Plan(byte[][] parts,String hashes){}
    static Plan load(Profile p,Path folder)throws Exception{
        Path pars=folder.resolve("parameters.bin"),tabs=folder.resolve("bindings.bin");
        require(Files.size(pars)==p.bytes && Files.size(tabs)<=p.length(1)+p.length(2)+p.length(3),"LAYOUT_SIZE");
        byte[] b=Files.readAllBytes(tabs),par=Files.readAllBytes(pars);
        String hash=PirApplicationLoad.hash(par)+" "+PirApplicationLoad.hash(b);
        require(hash.equals(Files.readString(folder.resolve("digest.txt")).trim()),"DAMAGED_INPUT");
        byte[][] t={null,null,null,null,par};
        int pos=0;
        for(int i=1;i<=3;i++){
            require(pos+2<=b.length,"LAYOUT_HEADER");
            int n=2+word(b,pos)*(i==2?4:2);
            require(n<=p.length(i) && pos+n<=b.length && (i!=3 || n==p.length(i)),"LAYOUT_SIZE");
            t[i]=Arrays.copyOfRange(b,pos,pos+n);pos+=n;
        }
        require(pos==b.length,"LAYOUT_TRAILING");
        int count=word(t[1],0),prev=0;
        for(int k=2;k<t[1].length;k+=2){
            int ga=word(t[1],k);require(ga>prev,"LAYOUT_GA");prev=ga;
        }
        Set<Integer> active=new HashSet<>(),groups=new HashSet<>(),links=new HashSet<>();
        Map<Integer,Byte> sizes=new HashMap<>();
        for(int k=2;k<t[2].length;k+=4){
            int g=word(t[2],k),n=word(t[2],k+2);
            require(g>0 && g<=count && n>0 && n<=p.objects && links.add(g*65536+n),"COT_LINK_MISMATCH");
            byte size=t[3][n*2+1];
            require(size>=0 && size<=14 && sizes.getOrDefault(g,size)==size,"LAYOUT_DPT");
            sizes.put(g,size);active.add(n);groups.add(g);
        }
        require(groups.size()==count,"LAYOUT_UNUSED");
        for(int i=1;i<=p.objects;i++)
            require(((t[3][i*2]&4)!=0)==active.contains(i),"COT_LINK_MISMATCH");
        return new Plan(t,hash);
    }

    static final class Device implements PirApplicationLoad.Bus,AutoCloseable {
        final ManagementClientImpl mc;
        final Profile profile;
        private SystemBLayout layout;
        final Destination dest;
        Device(ManagementClientImpl mc,IndividualAddress a,Profile profile){
            this.mc=mc;this.profile=profile;dest=mc.createDestination(a,true);
        }
        public void close(){dest.close();}
        public int fillByte(){return profile.fill;}
        public byte[] prop(int i,int pid)throws Exception{return mc.readProperty(dest,i,pid,1,1);}
        public void property(int i,int pid,byte[] b)throws Exception{
            require(i>=1 && i<=4 && pid==5,"LAYOUT_PROPERTY");mc.writeProperty(dest,i,pid,1,1,b);
        }
        int used(int index){return layout.segment(index).used();}
        private int memoryAddress(int i,int offset,int length){
            require(layout!=null,"LAYOUT_NOT_CHECKED");
            return layout.segment(i).address(offset,length);
        }
        public byte[] read(int i,int offset,int n)throws Exception{
            byte[] b=mc.readMemory(dest,memoryAddress(i,offset,n),n);
            require(b.length==n,"SHORT_READ");return b;
        }
        public void write(int i,int offset,byte[] data)throws Exception{
            mc.writeMemory(dest,memoryAddress(i,offset,data.length),data);
        }
        public void pause(int ms)throws InterruptedException{Thread.sleep(ms);}
    }
    static int get(PirApplicationLoad.Bus bus,int i,int pid)throws Exception{
        return PirApplicationLoad.number(bus.prop(i,pid));
    }
    static String identity(PirApplicationLoad.Bus bus,Profile p)throws Exception{
        if(bus instanceof Device device)device.layout=null;
        var discovered=SystemBLayout.discover(bus::prop,p.definition());
        String serial=HEX.formatHex(bus.prop(0,11));
        require(serial.length()==12 && serial.startsWith(p.app.substring(0,4)) &&
                HEX.formatHex(bus.prop(0,78)).equals(p.hardware) &&
                Arrays.equals(bus.prop(0,15),p.order.getBytes(StandardCharsets.US_ASCII)) &&
                (p.deviceCheck.equals("-") || HEX.formatHex(bus.prop(4,66)).equals(p.deviceCheck)),"PROFILE_MISMATCH");
        require(get(bus,0,54)==0,"MODE_ACTIVE");
        // Discovery is vendor independent. Keep the previously verified write boundary
        // for this device, even if the new layout would be structurally valid for reading.
        for(int i=1;i<=4;i++){
            var segment=discovered.segment(i);
            require(segment.start()==p.approvedStarts[i] && segment.format()==0x32,"LAYOUT "+i);
        }
        if(bus instanceof Device device)device.layout=discovered;
        return serial;
    }
    static void records(PirApplicationLoad.Bus bus,Plan plan,String failure)throws Exception{
        for(int i=1;i<=4;i++)require(Arrays.equals(control(plan.parts[i]),bus.prop(i,27)),failure+" "+i);
    }
    // Only single-application System B commands cross the process boundary.
    // The XML can select order, never a memory address or an arbitrary property.
    record Procedure(String mode,String deviceCheck,List<String> steps) {
        static Procedure parse(Profile p,Plan before,Plan target,String text){
            boolean parameters=before==null || !Arrays.equals(before.parts[4],target.parts[4]);
            boolean tables=before==null;
            for(int i=1;i<=3;i++)tables|=before==null || !Arrays.equals(before.parts[i],target.parts[i]);
            String mode=before==null?"ap1":parameters?(tables?"par,grp":"par"):tables?"grp":"none";
            String[] tokens=text.split(" ",-1);
            require(tokens.length>=4 && tokens.length<=24 && tokens[0].equals("SB1") &&
                    tokens[1].equals(p.app) && tokens[2].equals(p.deviceCheck) && tokens[3].equals(mode),"PROCEDURE_HEADER");
            var steps=List.of(tokens).subList(4,tokens.length);
            int[] phase=new int[5];
            String sequence="ULAWC";
            int stage=0,open=0;
            for(var op:steps){
                require(op.matches("[ULWC][1-4]|A[1-3]|A4:(0|255)"),"PROCEDURE_OPCODE");
                int i=op.charAt(1)-'0',next=sequence.indexOf(op.charAt(0));
                require((i==4?parameters:tables) && phase[i]==next,"PROCEDURE_SEGMENT");
                int group=next==2?1:next;
                require(group>=stage && (open==0 || (next==2 && open==i)),"PROCEDURE_ORDER");
                if(next==1)open=i;
                if(next==2)open=0;
                if(op.startsWith("A4"))require(op.equals("A4:"+p.fill),"PROCEDURE_FILL");
                phase[i]++;stage=group;
            }
            for(int i=1;i<=4;i++)require(phase[i]==((i==4?parameters:tables)?5:0),"PROCEDURE_INCOMPLETE");
            return new Procedure(mode,tokens[2],steps);
        }
    }
    static void write(PirApplicationLoad.Bus bus,int i,Plan before,Plan target)throws Exception{
        byte[] next=target.parts[i];
        byte[] old=before!=null && i==4?before.parts[4]:null;
        int written=0;
        for(int pos=0;pos<next.length;){
            if(old!=null && old[pos]==next[pos]){pos++;continue;}
            int end=Math.min(pos+46,next.length);
            if(old!=null)while(end>pos+1 && old[end-1]==next[end-1])end--;
            bus.write(i,pos,Arrays.copyOfRange(next,pos,end));
            written+=end-pos;
            bus.pause(65);pos=end;
            event("BLOCK|WRITE|"+i+"|"+pos+"/"+next.length);
        }
        event("WRITTEN|"+i+"|"+written);
    }
    static boolean transfer(PirApplicationLoad.Bus bus, Profile p, Plan before, Plan target,
                            Procedure flow,PirApplicationLoad.BeforeUnload commit)throws Exception{
        if(before!=null)records(bus,before,"STALE_MCB");
        if(flow.steps.isEmpty())return false;
        commit.start();
        for(var op:flow.steps){
            int i=op.charAt(1)-'0';
            switch(op.charAt(0)){
                case 'U' -> PirApplicationLoad.send(bus,i,4,0,0);
                case 'L' -> PirApplicationLoad.send(bus,i,1,0,2);
                case 'A' -> {
                    // Replace master template table sizes with actual image lengths.
                    PirApplicationLoad.send(bus,i,3,target.parts[i].length,2,i==4 && before==null);
                    require(get(bus,i,7)==p.approvedStarts[i],"LAYOUT_MOVED");
                }
                case 'W' -> write(bus,i,before,target);
                case 'C' -> {
                    PirApplicationLoad.send(bus,i,2,0,1);
                    require(Arrays.equals(control(target.parts[i]),bus.prop(i,27)),"FINAL_MISMATCH "+i);
                }
                default -> throw new IllegalStateException("PROCEDURE_OPCODE");
            }
        }
        return true;
    }
    static void event(String msg){System.out.println("COMMISSION|"+msg);}
    static void verify(Device bus,Plan goal)throws Exception{
        for(int i=1;i<=4;i++){
            var b=goal.parts[i];
            for(int j=0;j<b.length;j+=48){
                int end=Math.min(j+48,b.length);
                require(Arrays.equals(bus.read(i,j,end-j),Arrays.copyOfRange(b,j,end)),"FINAL_MISMATCH "+i+"@"+j);
                event("BLOCK|VERIFY|"+i+"|"+end+"/"+b.length);
            }
        }
    }
    public static void main(String[] args)throws Exception{
        boolean verify=args.length==4 && args[3].equals("--verify");
        require((args.length==3 || verify) && Set.of("full","partial").contains(args[0]),"INVALID_TARGET");
        var address=new IndividualAddress(args[1]);
        require(address.toString().equals(args[1]) && address.getDevice()!=0 &&
                !address.equals(PirCycleTrial.TOOL),"INVALID_TARGET");
        boolean partial=args[0].equals("partial");
        var p=SENSOR;
        Path dir=Path.of(args[2]),plan=Path.of(dir+".plan");
        var target=load(p,plan.resolve("target"));
        var previous=partial?load(p,plan.resolve("expected")):null;
        Path procedure=plan.resolve("procedure.txt");
        require(Files.isRegularFile(procedure) && Files.size(procedure)<=256,"PROCEDURE_MISSING");
        var flow=Procedure.parse(p,previous,target,Files.readString(procedure));
        event("PROCEDURE|"+flow.mode);
        PirApplicationLoad.log("PROCEDURE_ORDER "+flow.steps);
        var cancelFile=Path.of(dir+".cancel");
        Runnable check=()->{if(Files.exists(cancelFile))throw new CancellationException();};
        check.run();
        Files.createDirectory(dir);
        String usb=KitUsb.configured();
        try(var link=KitUsb.open(KitUsb.discover(usb),PirCycleTrial.TOOL,usb);
            var mc=new ManagementClientImpl(link)){
            var listener=GroupOnce.monitor(new PrintWriter(System.out,true,StandardCharsets.UTF_8),true);
            link.addLinkListener(listener);
            mc.responseTimeout(Duration.ofSeconds(9));
            event("TARGET|"+address);
            String id;
            boolean changed;
            try(var bus=new Device(mc,address,p)){
                require(PirApplicationLoad.number(mc.readDeviceDesc(bus.dest,0))==0x07b0,"PROFILE_MISMATCH");
                id=address+"|07B0|"+p.app+"|"+identity(bus,p);
                check.run();
                if(partial){
                    require(id.equals(Files.readString(plan.resolve("expected/identity.txt")).trim()),"STALE_DEVICE");
                    event("CRC");
                }
                changed=transfer(bus,p,previous,target,flow,()->{
                    check.run();event("COMMIT");
                    require("GO".equals(new BufferedReader(new InputStreamReader(System.in,StandardCharsets.UTF_8)).readLine()),"PLAN_ABORTED");
                    check.run();
                    Files.writeString(dir.resolve("started"),java.time.Instant.now().toString(),StandardOpenOption.CREATE_NEW);
                });
            }
            if(changed){
                event("RESTART");Thread.sleep(1000);
                try(var d=mc.createDestination(address,false)){mc.restart(d);}
                Thread.sleep(9500);
            }else check.run();
            event("FINAL");
            try(var bus=new Device(mc,address,p)){
                require(PirApplicationLoad.number(mc.readDeviceDesc(bus.dest,0))==0x07b0 &&
                    id.equals(address+"|07B0|"+p.app+"|"+identity(bus,p)),"PROFILE_MISMATCH");
                records(bus,target,"FINAL_MISMATCH");
                if(verify){event("VERIFY");verify(bus,target);}
            }
            Files.writeString(dir.resolve("verified.identity"),id,StandardOpenOption.CREATE_NEW);
            Files.writeString(dir.resolve("finished"),(changed?(verify?"VERIFIED ":"COMMITTED "):"NO_CHANGE ")+target.hashes,StandardOpenOption.CREATE_NEW);
            PirApplicationLoad.log(!changed?"NO_CHANGES_VERIFIED":partial?"PARTIAL_DOWNLOAD_PASS":"FULL_RELOAD_PASS");
            link.removeLinkListener(listener);
        }
    }
}
