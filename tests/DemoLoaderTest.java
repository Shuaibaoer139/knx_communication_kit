import java.lang.reflect.Proxy;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.nio.file.*;
import java.util.*;
import tuwien.auto.calimero.mgmt.ManagementClient;

/** In-memory KNX properties and segments. Does not instantiate any USB link. */
public final class DemoLoaderTest {
    static final class Device {
        final DemoDatabaseLoad.Product p;
        final byte[][] memory=new byte[5][];
        final int[] state={0,1,1,1,1};
        int run=1, writes;
        boolean wrong, corrupt;
        Device(DemoDatabaseLoad.Product p){this.p=p;}

        byte[] prop(int i,int id){
            return switch(id){
                case 1 -> new byte[]{(byte)PirApplicationLoad.TYPE[i]};
                case 5 -> new byte[]{(byte)state[i]};
                case 6 -> new byte[]{(byte)run};
                case 7 -> ByteBuffer.allocate(4).putInt(p.pointer(i)).array();
                case 12 -> new byte[]{3,55};
                case 13 -> new byte[]{3,55,0,(byte)p.number(),0};
                case 15 -> String.format(Locale.ROOT,"%010d",wrong?40:p.order()).getBytes(StandardCharsets.US_ASCII);
                case 27 -> memory[i]==null?new byte[8]:PirApplicationLoad.control(memory[i]);
                case 54 -> new byte[]{0};
                default -> throw new AssertionError("unexpected property "+id);
            };
        }
        int index(int address,int n){
            for(int i=1;i<=4;i++)
                if(memory[i]!=null && address>=p.pointer(i) && address+n<=p.pointer(i)+memory[i].length)return i;
            throw new AssertionError("memory outside allocated segment");
        }
        ManagementClient client(){
            return (ManagementClient)Proxy.newProxyInstance(getClass().getClassLoader(),new Class<?>[]{ManagementClient.class},
                (proxy,method,a)->{
                    switch(method.getName()){
                        case "createDestination":return null;
                        case "readDeviceDesc":return new byte[]{7,(byte)176};
                        case "readProperty":return prop((int)a[1],(int)a[2]);
                        case "writeProperty":{
                            int i=(int)a[1];byte[] b=(byte[])a[5];writes++;
                            switch(b[0]){
                                case 4 -> {state[i]=0;memory[i]=null;}
                                case 1 -> {require(state[i]==0);state[i]=2;}
                                case 3 -> {
                                    require(state[i]==2);
                                    memory[i]=new byte[ByteBuffer.wrap(b).getInt(2)];
                                    Arrays.fill(memory[i],(byte)0x5a);
                                    if(b[6]==1)Arrays.fill(memory[i],b[7]);
                                }
                                case 2 -> {require(state[i]==2);state[i]=1;}
                                default -> throw new AssertionError();
                            }
                            return null;
                        }
                        case "writeMemory":{
                            int address=(int)a[1];byte[] data=(byte[])a[2];int i=index(address,data.length);
                            require(state[i]==2 && data.length<=12);
                            System.arraycopy(data,0,memory[i],address-p.pointer(i),data.length);writes++;
                            return null;
                        }
                        case "readMemory":{
                            int address=(int)a[1],length=(int)a[2],i=index(address,length),off=address-p.pointer(i);
                            byte[] data=Arrays.copyOfRange(memory[i],off,off+length);
                            if(corrupt)data[0]^=1;
                            return data;
                        }
                        default:throw new AssertionError(method.getName());
                    }
                });
        }
    }
    interface Task {void run()throws Exception;}
    static void require(boolean ok){if(!ok)throw new AssertionError();}
    static void rejects(String message,Task task)throws Exception{
        try{task.run();}catch(IllegalStateException e){if(e.getMessage().contains(message))return;throw e;}
        throw new AssertionError("expected "+message);
    }
    static void stage(Path dst,Path src,DemoDatabaseLoad.Product p)throws Exception{
        for(String name:List.of("default","custom","max")){
            String key=p.number()+"/"+name;
            if(!DemoDatabaseLoad.APPROVED.containsKey(key))continue;
            Files.createDirectories(dst.resolve(key));
            for(int i=1;i<=4;i++)Files.copy(src.resolve(key+"/"+i+".bin"),dst.resolve(key+"/"+i+".bin"));
        }
    }
    public static void main(String[] args)throws Exception{
        int[] probes={0};
        require(DemoDatabaseLoad.startup(()->{
            if(++probes[0]==1)throw new tuwien.auto.calimero.KNXTimeoutException("transient");
            return true;
        },0) && probes[0]==2);
        probes[0]=0;
        try{DemoDatabaseLoad.startup(()->{probes[0]++;throw new tuwien.auto.calimero.KNXTimeoutException("offline");},0);
            throw new AssertionError("retry must be bounded");}
        catch(tuwien.auto.calimero.KNXTimeoutException expected){require(probes[0]==2);}
        probes[0]=0;
        rejects("wrong target",()->DemoDatabaseLoad.startup(()->{probes[0]++;throw new IllegalStateException("wrong target");},0));
        require(probes[0]==1);
        Path source=Path.of(args[0]);int count=0;
        for(var key:new TreeSet<>(DemoDatabaseLoad.APPROVED.keySet())){
            var p=DemoDatabaseLoad.Product.of(Integer.parseInt(key.split("/")[0]));
            String mode=key.split("/")[1];
            Path root=Files.createTempDirectory(source,"simulate-");stage(root,source,p);
            var plan=DemoDatabaseLoad.load(root,p,mode);
            var dev=new Device(p);
            require(DemoDatabaseLoad.detect(dev.client()).equals(p));
            dev.wrong=true;rejects("order",()->DemoDatabaseLoad.detect(dev.client()));dev.wrong=false;
            try(var bus=new DemoDatabaseLoad.DemoBus(dev.client(),p,plan){public void pause(int ms){}}){
                require(DemoDatabaseLoad.inspect(bus,root).equals("factory"));
                dev.wrong=true;
                rejects("order",()->DemoDatabaseLoad.program(bus));dev.wrong=false;
                dev.run=0;rejects("not running",()->DemoDatabaseLoad.inspect(bus,root));dev.run=1;
                require(dev.writes==0);
                DemoDatabaseLoad.program(bus);
                require(Arrays.deepEquals(plan,dev.memory));
                require(DemoDatabaseLoad.inspect(bus,root).equals(mode));
                int writes=dev.writes;
                DemoDatabaseLoad.backup(bus,root,mode);
                for(int i=1;i<=4;i++)require(Arrays.equals(plan[i],Files.readAllBytes(root.resolve("backup-"+i+".bin"))));
                dev.corrupt=true;
                var bad=Files.createDirectory(root.resolve("bad"));stage(bad,source,p);
                rejects("previous data differs",()->DemoDatabaseLoad.backup(bus,bad,mode));
                dev.corrupt=false;dev.memory[4][0]^=1;
                rejects("unrecognized prior",()->DemoDatabaseLoad.inspect(bus,root));
                require(dev.writes==writes);
                // Keep the overall SHA unchanged while moving one byte across a table boundary.
                var a=root.resolve(key+"/1.bin");var b=root.resolve(key+"/2.bin");
                Files.write(a,new byte[]{plan[2][0]},StandardOpenOption.APPEND);
                Files.write(b,Arrays.copyOfRange(plan[2],1,plan[2].length));
                rejects("layout",()->DemoDatabaseLoad.load(root,p,mode));
                Files.write(a,new byte[]{0},StandardOpenOption.APPEND);
                rejects("plan hash mismatch",()->DemoDatabaseLoad.load(root,p,mode));
            }
            count++;
        }
        require(count==17);
        System.out.println("DEMO_LOADER_PASS 17 simulated products/plans, memory, backup and rejection checks");
    }
}
