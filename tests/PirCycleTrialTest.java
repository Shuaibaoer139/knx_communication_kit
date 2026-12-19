import java.lang.reflect.Proxy;
import java.nio.file.*;
import java.util.*;
import tuwien.auto.calimero.mgmt.ManagementClient;

public class PirCycleTrialTest {
    public static void main(String[] args) throws Exception {
        Path dir = Files.createTempDirectory(Path.of(args[0]),"sim-");
        byte[] memory = HexFormat.of().parseHex("0A1E01F0FFF0FFFFFFFFFFFF");
        int[] writes = {0};
        ManagementClient mock = (ManagementClient) Proxy.newProxyInstance(ManagementClient.class.getClassLoader(),
            new Class<?>[] {ManagementClient.class}, (o,m,a)-> {
                switch(m.getName()) {
                    case "createDestination": return null;
                    case "readMemory":
                        if ((int)a[1] != 0x2298 || (int)a[2] != 12) throw new AssertionError();
                        return memory.clone();
                    case "writeMemory":
                        byte[] b = (byte[])a[2];
                        if ((int)a[1] != 0x2299 || b.length != 1) throw new AssertionError();
                        memory[1] = b[0]; writes[0]++; return null;
                    default: throw new AssertionError(m.getName());
                }
            });
        PirCycleTrial.change(mock,30,15,dir.resolve("a"));
        if (memory[1] != 15) throw new AssertionError();
        PirCycleTrial.change(mock,15,30,dir.resolve("b"));
        if (memory[1] != 30) throw new AssertionError();
        memory[0] = 11;
        try { PirCycleTrial.change(mock,30,15,dir.resolve("c")); throw new AssertionError(); }
        catch(IllegalStateException ok) {}
        if (writes[0] != 2) throw new AssertionError("unexpected write");
        System.out.println("PASS simulated 30 -> 15 -> 30, reject changed sample");
    }
}
