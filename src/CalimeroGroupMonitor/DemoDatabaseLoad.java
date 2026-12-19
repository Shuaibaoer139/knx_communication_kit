import java.io.ByteArrayOutputStream;
import java.nio.file.*;
import java.time.Duration;
import java.util.*;
import tuwien.auto.calimero.*;
import tuwien.auto.calimero.link.KNXNetworkLinkUsb;
import tuwien.auto.calimero.link.medium.TPSettings;
import tuwien.auto.calimero.mgmt.*;
import tuwien.auto.calimero.serial.usb.UsbConnectionFactory;

/** Isolated G070 download fixtures. Only allow matched firmware and signed bench project profiles.
 * Uses the same System B control transactions as the PIR application loader. */
public final class DemoDatabaseLoad {
    static final Map<String,String> APPROVED=Map.ofEntries(
        Map.entry("224/default","874C04E0F0E181CFB2FB0B7AB0A1F0E0E8DD2BB7796402EF9D0CB1FD8A376F64"),
        Map.entry("225/default","C7DFBBB7D64B2CD09F9F918F831DE134E9123C95F0871F86A8BD6715B760882F"),
        Map.entry("222/default","874C04E0F0E181CFB2FB0B7AB0A1F0E0E8DD2BB7796402EF9D0CB1FD8A376F64"),
        Map.entry("223/default","C7DFBBB7D64B2CD09F9F918F831DE134E9123C95F0871F86A8BD6715B760882F"),
        Map.entry("93/default","5032520A1DA9642BC5C8C4678317F83351DD4FD90F11043E6C92C90963EC9853"),
        Map.entry("157/default","E89858A2031EDC3784AB53F8563EC78656DAC3402113BEC1CFFDE1D23AB50444"),
        Map.entry("155/default","A4585BC43EF20EBBC72E4B07825AA88DA490EFD08B1CEAA3C5CC5F99D6C1E569"),
        Map.entry("166/default","8CEDA55342766C8D6A4A89C215C618943EAE28B55A92A006E67433F2FB062D2C"),
        Map.entry("166/custom","11442FD151F099066BC6799F1A939B3C27C86ACE8AE3D3ED38B61E028EFBDD0F"),
        Map.entry("94/default","5032520A1DA9642BC5C8C4678317F83351DD4FD90F11043E6C92C90963EC9853"),
        Map.entry("94/custom","44911FC348219990FF6B7CE44A496C555235700BE2CB2D996CF41D9DDA0A001F"),
        Map.entry("159/default","E89858A2031EDC3784AB53F8563EC78656DAC3402113BEC1CFFDE1D23AB50444"),
        Map.entry("159/custom","DC99B553DDF54D15BEB8901A5DA1458FF77256159C012B75643F4F7A4B164B6D"),
        Map.entry("159/max","437E0D85CBFF5783D17C89120A450CE1CE06A52367C343CDC94FA4EA8DB62353"),
        Map.entry("158/default","A4585BC43EF20EBBC72E4B07825AA88DA490EFD08B1CEAA3C5CC5F99D6C1E569"),
        Map.entry("158/custom","09637D3CD5F0316A4C4511939D61A90E6878D8C26315CF01E5EA8F7BCAFFECC5"),
        Map.entry("158/max","442F6345A7B99F2252E7566066FB29E032D441C2D3B6FD8F64AA6EC511799E58")
    );
    record Product(int number,int order,int ga,int capacity,int size) {
        int pointer(int object){
            return switch(object){
                case 1->4098;
                case 2->4100+2*ga;
                case 3->4102+6*ga;
                case 4->4104+6*ga+2*capacity;
                default->throw new IllegalArgumentException("object");
            };
        }
        static Product of(int n){
            return switch(n){
                case 166->new Product(n,50,253,227,4096);
                case 222,224->new Product(n,60,400,117,2048);
                case 223,225->new Product(n,61,400,219,2048);
                case 93,94->new Product(n,70,4000,2049,27648);
                case 157,159->new Product(n,80,2500,1902,6144);
                case 155,158->new Product(n,81,4500,3803,11264);
                default->throw new IllegalArgumentException("unsupported demo");
            };
        }
    }
    static void check(boolean ok,String why){PirApplicationLoad.check(ok,why);}
    static void log(String text){PirApplicationLoad.log(text);}
    static String hex(byte[] b){return PirApplicationLoad.HEX.formatHex(b);}
    static class DemoBus extends PirApplicationLoad.LinkBus {
        final Product p;
        final byte[][] segments;
        DemoBus(ManagementClient client,Product model,byte[][] data){super(client);p=model;segments=data;}
        @Override public void property(int i,int pid,byte[] data)throws Exception{
            check(i>=1 && i<=4 && pid==5 && data.length==10,"control OP");
            if(data[0]==3 && i==3){data=data.clone();data[6]=1;data[7]=0;}
            super.property(i,pid,data);
        }
        int location(int i,int off,int size) {
            check(i>=1 && i<=4 && off>=0 && size>0 && size<=12 && off+size<=segments[i].length,"range");
            return p.pointer(i)+off;
        }
        @Override public byte[] read(int i,int off,int size)throws Exception {
            return mc.readMemory(current(),location(i,off,size),size);
        }
        @Override public void write(int i,int off,byte[] b)throws Exception {
            mc.writeMemory(current(),location(i,off,b.length),b);
        }
        int num(int i,int pid)throws Exception{return PirApplicationLoad.number(prop(i,pid));}
        void describe()throws Exception {
            String dd=hex(mc.readDeviceDesc(current(),0));
            String maker=hex(prop(0,12)), app=hex(prop(4,13));
            String order=new String(prop(0,15),java.nio.charset.StandardCharsets.US_ASCII).replaceAll("[^0-9]","?");
            int running=num(4,6);
            System.out.println("DEVICE|"+dd+"|"+maker+"|"+app+"|"+order+"|"+running);
        }
        void identity()throws Exception {identity(false);}
        void identity(boolean programming)throws Exception {
            check(hex(mc.readDeviceDesc(current(),0)).equals("07B0"),"DD0");
            check(num(0,12)==823 && num(0,54)==(programming?1:0),"manufacturer or programming state");
            check(new String(prop(0,15),java.nio.charset.StandardCharsets.US_ASCII).equals(String.format(Locale.ROOT,"%010d",p.order)),"order");
            check(hex(prop(4,13)).equals(String.format(Locale.ROOT,"0337%04X00",p.number)),"application");
            for(int i=1;i<=4;i++)check(num(i,1)==PirApplicationLoad.TYPE[i] && num(i,7)==p.pointer(i),"object or pointer "+i);
            log("IDENTITY 1.1.1 app="+p.number+" order="+p.order+" DD0=07B0");
        }
        void verify(int i,String stage)throws Exception {
            byte[] expected=PirApplicationLoad.control(segments[i]),actual=prop(i,27);
            int state=num(i,5);
            log(stage+" OBJECT "+i+" state="+state+" mcb="+hex(actual)+" expected="+hex(expected));
            check(state==1 && Arrays.equals(expected,actual),"MCB "+i);
        }
        void sample(int i,int off,int size)throws Exception {
            var buf=read(i,off,size);
            log("READBACK "+i+" "+off+" "+hex(buf));
            check(Arrays.equals(buf,Arrays.copyOfRange(segments[i],off,off+size)),"readback "+i+" "+off);
        }
        void writeSegment(int i)throws Exception{
            byte[] b=segments[i]; int written=0,calls=0;
            for(int off=0;off<b.length;){
                if(i>=3 && b[off]==(byte)(i==4?255:0)){off++;continue;}
                int end=Math.min(off+12,b.length);
                if(i>=3)while(end>off+1 && b[end-1]==(byte)(i==4?255:0))end--;
                write(i,off,Arrays.copyOfRange(b,off,end));written+=end-off;calls++;
                if(calls%80==0)log("BLOCK "+i+" "+end+"/"+b.length);
                off=end;
            }
            log("WROTE "+i+" total="+b.length+" payload="+written+" frames="+calls);
            sample(i,0,Math.min(b.length,12));
            if(b.length>12)sample(i,b.length-12,12);
        }
    }
    static void program(DemoBus bus)throws Exception {
        Product p=bus.p;
        byte[][] segments=bus.segments;
        bus.identity();
        for(int i:new int[]{4,3,2,1}){
            int state=bus.num(i,5);log("BEFORE "+i+" "+state);
            if(state!=0)PirApplicationLoad.send(bus,i,4,0,0);
        }
        for(int i:new int[]{4,3,1,2}){
            PirApplicationLoad.send(bus,i,1,0,2);
            PirApplicationLoad.send(bus,i,3,segments[i].length,2);
            check(bus.num(i,7)==p.pointer(i),"pointer changed");
        }
        for(int i:new int[]{4,3,2,1})bus.writeSegment(i);
        for(int i:new int[]{4,3,2,1}){
            PirApplicationLoad.send(bus,i,2,0,1);
            bus.verify(i,"COMMIT");
        }
    }
    // The application ID differentiates secure and nonsecure variants sharing an order.
    static Product detect(ManagementClient mc)throws Exception{
        try(var probe=new PirApplicationLoad.LinkBus(mc)){
            check(hex(mc.readDeviceDesc(probe.current(),0)).equals("07B0") &&
                PirApplicationLoad.number(probe.prop(0,12))==823,"manufacturer or mask");
            byte[] id=probe.prop(4,13);
            check(id.length==5 && id[0]==3 && id[1]==0x37 && id[4]==0,"application");
            Product p=Product.of((id[2]&255)*256+(id[3]&255));
            check(new String(probe.prop(0,15),java.nio.charset.StandardCharsets.US_ASCII)
                .equals(String.format(Locale.ROOT,"%010d",p.order)),"order");
            return p;
        }
    }
    interface StartupRead<T>{T read()throws Exception;}
    static <T> T startup(StartupRead<T> probe,long pause)throws Exception{
        // Retry only a transient initial read. No programming, allocation or writes in this scope.
        try{return probe.read();}
        catch(KNXDisconnectException | KNXTimeoutException pending){
            log("WAIT_DEVICE "+pending.getClass().getSimpleName());
            Thread.sleep(pause);
            return probe.read();
        }
    }
    static void confirmProgramming(Product p,byte[][] segments,ManagementClientImpl client)throws Exception {
        var line=new PirCommission.Live(client);
        boolean wasOn=startup(()->{
            boolean active=line.mode(PirCommission.TARGET);
            try(var bus=new DemoBus(client,p,segments)){bus.identity(active);}
            return active;
        },4000);
        var prior=PirCommission.unique(line);
        check(wasOn?PirCommission.TARGET.equals(prior):prior==null,"PROGRAMMING_CONFLICT");
        try{
            if(!wasOn)line.mode(PirCommission.TARGET,true);
            check(line.mode(PirCommission.TARGET) && PirCommission.TARGET.equals(PirCommission.unique(line)),"PROGRAM_NOT_CONFIRMED");
            try(var bus=new DemoBus(client,p,segments)){bus.identity(true);}
            log("PROGRAM_CONFIRMED 1.1.1 "+(wasOn?"existing":"automatic"));
        }finally{
            if(line.mode(PirCommission.TARGET)){
                try(var bus=new DemoBus(client,p,segments)){bus.identity(true);}
                line.mode(PirCommission.TARGET,false);
            }
        }
        check(!line.mode(PirCommission.TARGET),"PROGRAM_EXIT_FAILED");
        log("PROGRAM_OFF 1.1.1");
    }
    static void execute(Product p,byte[][] segments,ManagementClientImpl client)throws Exception {
        try(var bus=new DemoBus(client,p,segments)){
            program(bus);
        }
        PirApplicationLoad.restart(client);
        try(var bus=new DemoBus(client,p,segments)){
            bus.identity();
            for(int i=1;i<=4;i++)bus.verify(i,"FINAL");
            for(int i=1;i<=2;i++)bus.sample(i,0,segments[i].length);
            bus.sample(3,0,6);
            bus.sample(4,p.number==166?130:0,4);
            if(p.number==159||p.number==158)bus.sample(4,p.number==159?76:5244,1);
            int run=bus.num(4,6);
            log("RUN "+run);
            check(run==1,"application stopped");
        }
    }
    static byte[][] load(Path root,Product p,String mode)throws Exception {
        String key=p.number+"/"+mode;
        check(APPROVED.containsKey(key),"unsupported demo or plan");
        byte[][] data=new byte[5][];
        var all=new ByteArrayOutputStream();
        for(int i=1;i<=4;i++){
            data[i]=Files.readAllBytes(root.resolve(key).resolve(i+".bin"));all.write(data[i]);
        }
        check(PirApplicationLoad.hash(all.toByteArray()).equals(APPROVED.get(key)),"plan hash mismatch");
        // SHA covers the concatenation, so also pin how the stream is split across tables.
        int bindings=mode.equals("default")?0:1;
        check(data[1].length==2+2*bindings && data[2].length==2+4*bindings
            && data[4].length==p.size && data[3].length>=2 && data[3].length<=2+2*p.capacity
            && data[3].length==2+2*PirApplicationLoad.number(Arrays.copyOf(data[3],2)),"layout");
        return data;
    }
    static String inspect(DemoBus bus,Path root)throws Exception {
        bus.describe();
        bus.identity();
        check(bus.num(4,6)==1,"not running");
        byte[][] actual=new byte[5][];
        boolean blank=true;
        for(int i=1;i<=4;i++) {
            int state=bus.num(i,5);
            actual[i]=bus.prop(i,27);
            check(state==1 && actual[i].length==8,"device not loaded");
            System.out.println("SECTION|"+i+"|"+hex(actual[i])+"|"+hex(PirApplicationLoad.control(bus.segments[i])));
            blank &= Arrays.equals(actual[i],new byte[8]);
        }
        if(blank)return "factory";
        for(String option:List.of("default","custom","max")) {
            if(!APPROVED.containsKey(bus.p.number+"/"+option))continue;
            byte[][] known=load(root,bus.p,option);
            boolean same=true;
            for(int i=1;i<=4;i++)same &= Arrays.equals(PirApplicationLoad.control(known[i]),actual[i]);
            if(same)return option;
        }
        throw new IllegalStateException("unrecognized prior configuration");
    }
    static void backup(DemoBus bus,Path root,String prior)throws Exception {
        // An uncommissioned demo has no usable memory-control records.
        // Its restore source is the matching lab HEX, never an arbitrary readback.
        Files.writeString(root.resolve("previous.txt"),bus.p.number+"/"+prior,StandardOpenOption.CREATE_NEW);
        if(prior.equals("factory"))return;
        byte[][] known=load(root,bus.p,prior);
        try(var original=new DemoBus(bus.mc,bus.p,known)){
            original.identity();
            for(int i=1;i<=4;i++){
                byte[] data=PirApplicationLoad.readAll(original,i,known[i].length);
                check(Arrays.equals(known[i],data),"previous data differs from CRC profile");
                Files.write(root.resolve("backup-"+i+".bin"),data,StandardOpenOption.CREATE_NEW);
                System.out.println("BACKUP|"+i+"|"+data.length);
            }
        }
    }
    public static void main(String[] args)throws Exception {
        check((args.length==4 && Set.of("check","download","inspect").contains(args[0]))
            || (args.length==5 && args[0].equals("apply")),"invalid demo operation");
        if(args[0].equals("inspect") && args[2].equals("auto")){
            check(args[3].equals("default"),"automatic preview only");
            Path root=Path.of(args[1]);
            try(var link=KitUsb.open(PirCycleTrial.TOOL);var mc=new ManagementClientImpl(link)){
                mc.responseTimeout(Duration.ofSeconds(6));
                Product matched=startup(()->detect(mc),4000);
                System.out.println("AUTO_PRODUCT|"+matched.number);
                try(var bus=new DemoBus(mc,matched,load(root,matched,"default"))){
                    System.out.println("PRECHECK|"+inspect(bus,root));
                }
            }
            return;
        }
        Product p=Product.of(Integer.parseInt(args[2]));
        String mode=args[3];var segments=load(Path.of(args[1]),p,mode);
        log("PLAN "+p.number+" "+mode+" "+APPROVED.get(p.number+"/"+mode));
        if(args[0].equals("check"))return;
        try(var link=KitUsb.open(PirCycleTrial.TOOL);
            var client=new ManagementClientImpl(link)){
            client.responseTimeout(Duration.ofSeconds(6));
            if(args[0].equals("inspect") || args[0].equals("apply")){
                Path root=Path.of(args[1]);
                try(var bus=new DemoBus(client,p,segments)){
                    String prior=inspect(bus,root);
                    System.out.println("PRECHECK|"+prior);
                    if(args[0].equals("inspect"))return;
                    check(prior.equals(args[4]),"changed since preview");
                    check(!prior.equals(mode),"already configured");
                    // Full download uses the verified target directly. Do not copy the old image from the bus.
                }
            }
            confirmProgramming(p,segments,client);
            execute(p,segments,client);
        }
        log("DEMO_PASS "+p.number+" "+mode);
    }
}
