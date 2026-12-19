import java.nio.file.*;
import java.util.*;
import java.lang.reflect.Proxy;
import tuwien.auto.calimero.mgmt.ManagementClient;

public class PirBindingTest {
    public static void main(String[] args) throws Exception {
        byte[] original=Files.readAllBytes(Path.of(args[0]));
        byte[] memory=original.clone(), next=original.clone();
        int[] writes={0};
        next[3]=2;
        ManagementClient mc=(ManagementClient)Proxy.newProxyInstance(ManagementClient.class.getClassLoader(),
            new Class<?>[]{ManagementClient.class},(obj,method,a)->{
                if(method.getName().equals("createDestination"))return null;
                int addr=(int)a[1];
                int index=addr>=0x206e?addr-0x206e+10:addr>=0x157c?addr-0x157c+4:addr-0x1002;
                if(method.getName().equals("readMemory")) return Arrays.copyOfRange(memory,index,index+(int)a[2]);
                if(method.getName().equals("writeMemory")){
                    if(addr!=0x1004 || ((byte[])a[2]).length!=2)throw new AssertionError();
                    System.arraycopy(a[2],0,memory,index,2);writes[0]++;return null;
                }
                throw new AssertionError(method.getName());
            });
        PirBindings.replace(mc,original,next);
        PirBindings.replace(mc,next,original);
        if(writes[0]!=2 || !Arrays.equals(original,memory)) throw new AssertionError();
        next[5]=0;
        try{PirBindings.singleIndex(original,next);throw new AssertionError();}catch(IllegalStateException expected){}
        System.out.println("SIM_PASS");
    }
}
