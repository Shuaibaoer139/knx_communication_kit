import java.nio.ByteBuffer;
import java.nio.file.*;
import java.security.MessageDigest;
import java.time.Duration;
import java.time.OffsetDateTime;
import java.util.*;
import tuwien.auto.calimero.*;
import tuwien.auto.calimero.link.KNXNetworkLinkUsb;
import tuwien.auto.calimero.link.medium.TPSettings;
import tuwien.auto.calimero.mgmt.*;
import tuwien.auto.calimero.serial.usb.UsbConnectionFactory;

/** Application 1 reload for the installed M-0337 / 0081-00 PIR.
 * No physical address, PEI application, manufacturer or factory data is written. */
public final class PirApplicationLoad {
    static final IndividualAddress TARGET=PirCycleTrial.TARGET;
    static final int[] BASE={0,0x1002,0x157c,0x206e,0x2298};
    static final int[] TYPE={0,1,2,9,3,4};
    static final byte[] APP=HexFormat.of().parseHex("0337008100");
    static final HexFormat HEX=HexFormat.of().withUpperCase();
    static final String PARAM_HASH="8C55B1946806E12ED254575E6091C3F2BDA075CF77ECE21A09FFCBF0ADD6CA53";
    static final String TABLE_HASH="C49269D188FB9046081AC14B881B89645806E58CAD17F70F6B62F2B33E5CC0B9";
    enum Layout {
        PIR(BASE,APP,"30303030303030303430"),
        F023(new int[]{0,0x1002,0x105E,0x1114,0x1170},HEX.parseHex("0337F02301"),"30303030303030303330"),
        F023_V2(new int[]{0,0x1002,0x10B6,0x121C,0x12D0},HEX.parseHex("0337F02302"),"30303030303030303330");
        final int[] base;
        final byte[] application;
        final String order;
        Layout(int[] base,byte[] application,String order){
            this.base=base; this.application=application; this.order=order;
        }
        int location(int i,int offset,int length){
            if(this!=PIR){
                check(i>=1 && i<=4 && offset>=0 && length>0 && length<=12,"F023_RANGE");
                int end=i==4?base[4]+(this==F023_V2?547:275):base[i+1];
                check(offset<=end-base[i]-length,"F023_RANGE");
            }
            return base[i]+offset;
        }
    }
    interface Bus {
        default Layout layout(){return Layout.PIR;}
        default int fillByte(){return layout()==Layout.PIR?255:0;}
        byte[] prop(int index,int pid) throws Exception;
        void property(int index,int pid,byte[] data) throws Exception;
        byte[] read(int index,int offset,int length) throws Exception;
        void write(int index,int offset,byte[] data) throws Exception;
        void pause(int milliseconds) throws InterruptedException;
    }

    static class LinkBus implements Bus, AutoCloseable {
        final ManagementClient mc;
        Destination d;
        private final Layout selected;
        LinkBus(ManagementClient client) {this(client,Layout.PIR);}
        LinkBus(ManagementClient client,Layout layout) {mc=client;selected=layout;}
        public Layout layout(){return selected;}
        Destination current(){
            if(d==null)d=mc.createDestination(TARGET,true);
            return d;
        }
        public void close(){if(d!=null){d.close();d=null;}}
        private void timing(String op,int i,int field,long start){
            long ms=(System.nanoTime()-start)/1_000_000;
            if(ms>=600)log("SLOW_REQUEST "+op+" object="+i+" pid_or_offset="+field+" ms="+ms);
        }
        public byte[] prop(int i,int pid)throws Exception{
            long t=System.nanoTime();
            try{return mc.readProperty(current(),i,pid,1,1);}finally{timing("PROP_READ",i,pid,t);}
        }
        public void property(int i,int pid,byte[] bytes)throws Exception{
            long t=System.nanoTime();
            try{mc.writeProperty(current(),i,pid,1,1,bytes);}finally{timing("PROP_WRITE",i,pid,t);}
        }
        public byte[] read(int i,int off,int size)throws Exception{
            long t=System.nanoTime();
            try{return mc.readMemory(current(),layout().location(i,off,size),size);}finally{timing("MEM_READ",i,off,t);}
        }
        public void write(int i,int off,byte[] bytes)throws Exception{
            long t=System.nanoTime();
            try{mc.writeMemory(current(),layout().location(i,off,bytes.length),bytes);}finally{timing("MEM_WRITE",i,off,t);}
        }
        public void pause(int ms)throws InterruptedException{Thread.sleep(ms);}
    }
    static void log(String s){System.out.println(OffsetDateTime.now()+" "+s);}
    static void check(boolean good,String reason){if(!good)throw new IllegalStateException(reason);}
    static String hash(byte[] data)throws Exception{return HEX.formatHex(MessageDigest.getInstance("SHA-256").digest(data));}
    static int crc(byte[] data){
        int result=0x1d0f;
        for(byte b:data){
            result^=(b&255)<<8;
            for(int i=0;i<8;i++)result=((result<<1)^((result&0x8000)==0?0:0x1021))&65535;
        }
        return result;
    }
    static byte[] control(byte[] data){return ByteBuffer.allocate(8).putInt(data.length).put((byte)0).put((byte)255).putShort((short)crc(data)).array();}
    static byte[][] image(byte[] par,byte[] tables){
        var parsed=new PirTableUpdate.Image(tables);
        check(par.length==4096 && parsed.n[0]<=700 && parsed.n[1]<=700,"BAD_IMAGE");
        return new byte[][]{null,parsed.data[0],parsed.data[1],parsed.data[2],par};
    }
    static int number(byte[] value){
        check(value!=null && value.length>0 && value.length<=4,"INVALID_NUMBER");
        int n=0;for(byte b:value)n=(n<<8)|(b&255);return n;
    }
    static void identity(Bus bus)throws Exception{
        check(number(bus.prop(0,12))==0x337 && HEX.formatHex(bus.prop(0,15)).equals(bus.layout().order)
            && HEX.formatHex(bus.prop(0,78)).equals("0037FFFFFF01") && number(bus.prop(0,54))==0,"WRONG_DEVICE");
        for(int i=1;i<=4;i++)check(number(bus.prop(i,1))==TYPE[i] && number(bus.prop(i,7))==bus.layout().base[i],"LAYOUT "+i);
        if(bus.layout()==Layout.PIR)checkOptionalPei(bus);
        check(Arrays.equals(bus.prop(4,13),bus.layout().application),"APPLICATION_ID");
    }
    static void checkOptionalPei(Bus bus)throws Exception{
        check(number(bus.prop(5,1))==4 && number(bus.prop(5,7))==0,"PEI_PRESENT");
        int load=number(bus.prop(5,5));
        if(load==0)return;
        // This PIR also ships with a loaded but inert PEI placeholder. Never write object 5.
        check(load==1 && Arrays.equals(bus.prop(5,6),new byte[]{0})
            && Arrays.equals(bus.prop(5,13),new byte[5]),"PEI_PRESENT");
    }
    static byte[] readAll(Bus bus,int i,int size)throws Exception{
        byte[] data=new byte[size];
        for(int p=0;p<size;p+=12){
            int n=Math.min(12,size-p);
            byte[] chunk=bus.read(i,p,n);
            check(chunk.length==n,"SHORT_READ "+i+"/"+p);
            System.arraycopy(chunk,0,data,p,n);
            if(p%120==0 || p+n==size)System.out.println("COMMISSION|BLOCK|VERIFY|"+i+"|"+(p+n)+"/"+size);
        }
        return data;
    }
    static void verify(Bus bus,byte[][] expected,String phase)throws Exception{
        verify(bus,expected,phase,null);
    }
    static void verify(Bus bus,byte[][] expected,String phase,Path capture)throws Exception{
        identity(bus);
        for(int i=1;i<=4;i++) {
            check(number(bus.prop(i,5))==1,"NOT_LOADED "+i);
            byte[] mcb=bus.prop(i,27);
            log(phase+" MCB "+i+" "+HEX.formatHex(mcb));
            check(Arrays.equals(mcb,control(expected[i])),"MCB_MISMATCH "+i);
            byte[] actual=readAll(bus,i,expected[i].length);
            if(capture!=null) {
                Files.write(capture.resolve("object-"+i+".bin"),actual,StandardOpenOption.CREATE_NEW);
                Files.write(capture.resolve("mcb-"+i+".bin"),mcb,StandardOpenOption.CREATE_NEW);
            }
            check(Arrays.equals(actual,expected[i]),"VERIFY_BYTES "+i);
        }
        log(phase+" ALL_SEGMENTS_OK");
    }
    static void send(Bus bus,int i,int event,int length,int expected)throws Exception{
        send(bus,i,event,length,expected,true);
    }
    static void send(Bus bus,int i,int event,int length,int expected,boolean initialize)throws Exception{
        send(bus,i,event,length,expected,initialize,false);
    }
    static void send(Bus bus,int i,int event,int length,int expected,boolean initialize,boolean adaptive)throws Exception{
        byte[] data=new byte[10];data[0]=(byte)event;
        if(event==3){
            data[1]=11;
            ByteBuffer.wrap(data).putInt(2,length);
            if(i==4){data[6]=(byte)(initialize?1:0);data[7]=(byte)bus.fillByte();}
        }
        log("EVENT object="+i+" event="+event+" length="+length);
        try {bus.property(i,5,data);}
        catch(KNXInvalidResponseException response) {
            // PDT_CONTROL returns the one-byte state, not the ten-byte command.
            if(!response.getMessage().contains("10 written, 1 response"))throw response;
            log("CONTROL_STATUS_RESPONSE "+i+" checking PID5");
        }
        catch(KNXTimeoutException | KNXDisconnectException blank) {
            if(bus instanceof LinkBus link)link.close();
            bus.pause(1000);
            // Segment allocation has no distinct state transition: never infer it from state=2.
            if(event==3)throw blank;
            log("RECHECK_AFTER_TIMEOUT "+i);
        }
        int wait=i==4?600:200;
        bus.pause(adaptive?40:wait);
        int actual;
        try{actual=number(bus.prop(i,5));}
        catch(KNXTimeoutException | KNXDisconnectException transientRead){
            if(!adaptive)throw transientRead;
            if(bus instanceof LinkBus link)link.close();
            actual=-1;
        }
        // Only poll status again. Never repeat a load control command.
        if(adaptive && actual!=expected && actual!=3){
            bus.pause(wait-40);
            actual=number(bus.prop(i,5));
        }
        log("STATE "+i+" "+actual);
        check(actual==expected,"STATE_MISMATCH "+i+" got "+actual);
        if(event==3){
            byte[] allocation=bus.prop(i,27);
            if(adaptive && allocation.length==8 && ByteBuffer.wrap(allocation).getInt()!=length){
                bus.pause(wait);
                allocation=bus.prop(i,27);
            }
            log("ALLOCATION "+i+" "+HEX.formatHex(allocation));
            check(allocation.length==8 && ByteBuffer.wrap(allocation).getInt()==length,"BAD_ALLOCATION "+i);
        }
    }
    static void program(Bus bus,byte[][] data)throws Exception{
        program(bus,data,()->{});
    }
    interface BeforeUnload {void start()throws Exception;}
    static void unload(Bus bus,Runnable checkpoint,Set<Integer> selected)throws Exception{
        unload(bus,checkpoint,selected,null);
    }
    static void unload(Bus bus,Runnable checkpoint,Set<Integer> selected,BeforeUnload first)throws Exception{
        unload(bus,checkpoint,selected,first,false);
    }
    static void unload(Bus bus,Runnable checkpoint,Set<Integer> selected,BeforeUnload first,boolean adaptive)throws Exception{
        identity(bus);
        boolean started=false;
        // MV-07B0, ap1: object 5 is outside the application download.
        for(int i:new int[]{4,3,2,1}){
            if(!selected.contains(i))continue;
            checkpoint.run();
            int state=number(bus.prop(i,5));
            log("BEFORE_UNLOAD "+i+" "+state);
            if(first!=null)check(state==1,"PARTIAL_STATE_CHANGED "+i);
            if(state!=0){
                if(first!=null && !started){first.start();started=true;}
                send(bus,i,4,0,0,true,adaptive);
            }
        }
        for(int i=1;i<=4;i++){
            int state=number(bus.prop(i,5));
            check(state==(selected.contains(i)?0:1),"UNLOAD_VERIFY "+i);
        }
        log("UNLOAD_VERIFIED "+selected);
    }
    static void program(Bus bus,byte[][] data,Runnable checkpoint)throws Exception{
        program(bus,data,checkpoint,true);
    }
    static void program(Bus bus,byte[][] data,Runnable checkpoint,boolean verifyBytes)throws Exception{
        unload(bus,checkpoint,Set.of(1,2,3,4));
        for(int i:new int[]{4,3,1,2}){
            checkpoint.run();
            send(bus,i,1,0,2);
            send(bus,i,3,data[i].length,2);
            check(number(bus.prop(i,7))==bus.layout().base[i],"POINTER_CHANGED "+i);
        }
        for(int i:new int[]{4,3,2,1}){
            byte[] segment=data[i];
            for(int off=0;off<segment.length;off+=12){
                checkpoint.run();
                int end=Math.min(off+12,segment.length);
                byte[] chunk=Arrays.copyOfRange(segment,off,end);
                // Explicitly write even the FF padding so that this exercises the complete segment.
                bus.write(i,off,chunk);
                if(off%120==0 || end==segment.length)System.out.println("COMMISSION|BLOCK|WRITE|"+i+"|"+end+"/"+segment.length);
                if((off%480)==0 || end==segment.length)log("WRITE_SEGMENT "+i+" "+end+"/"+segment.length);
            }
            if(verifyBytes){
                check(Arrays.equals(readAll(bus,i,segment.length),segment),"LOAD_VERIFY "+i);
                log("VERIFIED_SEGMENT "+i+" "+segment.length);
            }
        }
        byte[] expectedId=bus.layout().application;
        if(!Arrays.equals(bus.prop(4,13),expectedId))bus.property(4,13,expectedId.clone());
        check(Arrays.equals(bus.prop(4,13),expectedId),"APP_ID_READBACK");
        for(int i:new int[]{4,3,2,1}){
            checkpoint.run();
            send(bus,i,2,0,1);
            byte[] actual=bus.prop(i,27);
            log("COMPLETED_MCB "+i+" "+HEX.formatHex(actual));
            check(Arrays.equals(actual,control(data[i])),"LOAD_MCB "+i);
        }
    }

    static void requestRestart(ManagementClientImpl mc)throws Exception{
        PirCycleTrial.hits.clear();
        log("REQUEST_APP_RESTART");
        try(Destination d=mc.createDestination(TARGET,false)){mc.restart(d);}
    }
    static void restart(ManagementClientImpl mc)throws Exception{
        requestRestart(mc);
        Thread.sleep(9000);
    }
    static void confirmRuntime(ManagementClientImpl mc,byte[][] data)throws Exception{
        String info=PirParameters.identify(mc);
        check(info.equals(PirCycleTrial.BASE),"POST_RESTART_PROFILE");
        try(var bus=new LinkBus(mc)){
            verify(bus,data,"RECONNECTED");
            check(number(bus.prop(4,6))==1,"NOT_RUNNING");
        }
        PirCycleTrial.observe(30);
        log("RUNTIME_PASS");
    }
    public static void main(String[] args)throws Exception{
        check(args.length==2 && Set.of("inspect","reload","recover","project").contains(args[0]),"mode and session directory required");
        Path dir=Path.of(args[1]);
        boolean recovery=args[0].equals("recover");
        if(!recovery)Files.createDirectory(dir);
        try(var link=KitUsb.open(PirCycleTrial.TOOL);
            var mc=new ManagementClientImpl(link)) {
            mc.responseTimeout(Duration.ofSeconds(5));
            PirCycleTrial.listen(link);
            if(!recovery) {
                String id=PirParameters.identify(mc);
                check(id.equals(PirCycleTrial.BASE),"UNEXPECTED_PROFILE");
                byte[] par=PirParameters.capture(mc,id),tables=PirParameters.tables(mc);
                check(PARAM_HASH.equals(hash(par)) && TABLE_HASH.equals(hash(tables)),"BENCH_CHANGED");
                Files.write(dir.resolve("parameters.bin"),par,StandardOpenOption.CREATE_NEW);
                Files.write(dir.resolve("bindings.bin"),tables,StandardOpenOption.CREATE_NEW);
                Files.writeString(dir.resolve("device.txt"),id,StandardOpenOption.CREATE_NEW);
                try(var bus=new LinkBus(mc)){
                    identity(bus);
                    byte[][] data=image(par,tables);
                    for(int i=1;i<=4;i++){
                        byte[] mcb=bus.prop(i,27);
                        check(Arrays.equals(mcb,control(data[i])) && number(bus.prop(i,5))==1,"BASE_MCB "+i);
                        Files.write(dir.resolve("mcb"+i+".bin"),mcb,StandardOpenOption.CREATE_NEW);
                        log("BACKUP_MCB "+i+" "+HEX.formatHex(mcb));
                    }
                    check(number(bus.prop(4,6))==1,"NOT_RUNNING");
                }
            }
            byte[] par=Files.readAllBytes(dir.resolve("parameters.bin")),tables=Files.readAllBytes(dir.resolve("bindings.bin"));
            check(PARAM_HASH.equals(hash(par)) && TABLE_HASH.equals(hash(tables)) &&
                Files.readString(dir.resolve("device.txt")).equals(PirCycleTrial.BASE),"INVALID_BACKUP");
            byte[][] data=image(par,tables);
            if(args[0].equals("project")) {
                Path staged=dir.resolveSibling(dir.getFileName()+".plan");
                byte[] stagedPar=Files.readAllBytes(staged.resolve("parameters.bin"));
                byte[] stagedTables=Files.readAllBytes(staged.resolve("bindings.bin"));
                check(Arrays.equals(stagedPar,par)&&Arrays.equals(stagedTables,tables),"PLAN_NOT_IDENTICAL");
                data=image(stagedPar,stagedTables);
                log("PROJECT_MATCH 4096+564");
            }
            for(int i=1;i<=4;i++)check(Arrays.equals(Files.readAllBytes(dir.resolve("mcb"+i+".bin")),control(data[i])),"BACKUP_MCB");
            log("PREFLIGHT_PASS");
            if(args[0].equals("inspect"))return;
            if(recovery)check(Files.exists(dir.resolve("started")) && !Files.exists(dir.resolve("finished")),"NOT_PENDING");
            else Files.writeString(dir.resolve("started"),OffsetDateTime.now().toString(),StandardOpenOption.CREATE_NEW);
            try(var bus=new LinkBus(mc)){
                program(bus,data);
            }
            restart(mc);
            confirmRuntime(mc,data);
            Files.writeString(dir.resolve("finished"),OffsetDateTime.now().toString(),StandardOpenOption.CREATE_NEW);
            log("FULL_RELOAD_PASS");
        }
    }
}
