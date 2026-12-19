import java.lang.reflect.Proxy;
import java.nio.file.*;
import java.util.*;
import tuwien.auto.calimero.mgmt.ManagementClient;
public class TableUpdateTest {
    public static void main(String[] args) throws Exception {
        byte[] packed=Files.readAllBytes(Path.of(args[0]));
        var before=new PirTableUpdate.Image(packed);
        byte[] after=new byte[570];
        byte[] header={0,2,0,1,0,2,0,2,0,2,0,1,0,1,0,1};
        System.arraycopy(header,0,after,0,header.length);
        System.arraycopy(packed,10,after,16,554);
        var pending=new PirTableUpdate.Image(after);
        byte[] memory=new byte[0x2298];
        Arrays.fill(memory,(byte)0xaa);
        for(int k=0;k<3;k++)System.arraycopy(before.data[k],0,memory,PirTableUpdate.base[k],before.data[k].length);
        byte[] original=memory.clone();
        ManagementClient mc=(ManagementClient)Proxy.newProxyInstance(ManagementClient.class.getClassLoader(),
            new Class<?>[]{ManagementClient.class},(obj,method,a)->{
                if(method.getName().equals("createDestination"))return null;
                int addr=(int)a[1];
                if(method.getName().equals("readMemory"))return Arrays.copyOfRange(memory,addr,addr+(int)a[2]);
                if(method.getName().equals("writeMemory")){
                    byte[] b=(byte[])a[2];
                    if(addr<0x1002 || addr+b.length>0x2298 || b.length>12)throw new AssertionError();
                    System.arraycopy(b,0,memory,addr,b.length);return null;
                }
                throw new AssertionError();
            });
        var saved=PirTableUpdate.backup(mc,before,pending,Files.createTempDirectory(Path.of(args[1]),"table-"));
        var target=PirTableUpdate.merge(saved,pending);
        PirTableUpdate.commit(mc,saved,target);
        if(!Arrays.equals(PirParameters.tables(mc),after) || pending.firstGroup!=2)throw new AssertionError();
        PirTableUpdate.commit(mc,target,saved);
        if(!Arrays.equals(memory,original))throw new AssertionError();
        after[9]=3;
        try{new PirTableUpdate.Image(after);throw new AssertionError();}catch(IllegalStateException ok){}
        System.out.println("ALIAS_SIM_PASS");
    }
}
