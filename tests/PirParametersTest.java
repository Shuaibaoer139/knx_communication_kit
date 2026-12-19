import java.lang.reflect.Proxy;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.Arrays;
import tuwien.auto.calimero.mgmt.ManagementClient;

public class PirParametersTest {
    static byte[] memory = new byte[4096];
    static int writes;
    static boolean reject;
    static final ManagementClient client=(ManagementClient)Proxy.newProxyInstance(
        ManagementClient.class.getClassLoader(), new Class<?>[] { ManagementClient.class }, (o,m,a)->{
            if(m.getName().equals("createDestination")) return null;
            int offset=(int)a[1]-0x2298;
            if(m.getName().equals("readMemory"))
                return Arrays.copyOfRange(memory,offset,offset+(int)a[2]);
            if(m.getName().equals("writeMemory")){
                byte[] data=(byte[])a[2]; writes++;
                if(!reject) System.arraycopy(data,0,memory,offset,data.length);
                return null;
            }
            throw new AssertionError(m.getName());
        });
    public static void main(String[] args) throws Exception {
        Path folder=Files.createTempDirectory(Path.of(args[0]),"diff-sim-");
        byte[] a=memory.clone(), b=a.clone();
        b[0]=11;b[1]=15;b[35]=11;
        if(PirParameters.ranges(a,b).size()!=2) throw new AssertionError("grouping");
        byte[] all=new byte[4096]; Arrays.fill(all,(byte)-1);
        if(PirParameters.ranges(a,all).size()!=342) throw new AssertionError("chunk cap");
        PirParameters.apply(client,a,b,folder.resolve("success"));
        if(writes!=2 || !Arrays.equals(memory,b) || !Arrays.equals(a,Files.readAllBytes(folder.resolve("success.backup.bin"))))
            throw new AssertionError("readback");
        try{PirParameters.apply(client,a,b,folder.resolve("stale"));throw new AssertionError("stale");}
        catch(IllegalStateException ok){if(!ok.getMessage().startsWith("STALE"))throw ok;}
        if(writes!=2)throw new AssertionError("stale write");
        reject=true;
        try{PirParameters.apply(client,b,a,folder.resolve("failed"));throw new AssertionError("verify");}
        catch(IllegalStateException ok){if(!ok.getMessage().startsWith("VERIFY_FAILED")) throw ok;}
        if(writes!=3 || !Arrays.equals(memory,b)) throw new AssertionError("did not stop");
        try{PirParameters.block(client,null,4095,2);throw new AssertionError("bounds");}
        catch(IllegalStateException ok){}
        System.out.println("PIR_DIFF=PASS");
    }
}
