import java.nio.file.*;
import java.time.*;
import java.util.*;
import tuwien.auto.calimero.*;
import tuwien.auto.calimero.link.*;
import tuwien.auto.calimero.link.medium.TPSettings;
import tuwien.auto.calimero.mgmt.*;
import tuwien.auto.calimero.serial.usb.UsbConnectionFactory;

/** Explicit, single restart on the isolated test PIR. Never sets a restart type or reset code. */
public class PirRestartCheck {
    static void check(boolean ok, String text) { if (!ok) throw new IllegalStateException(text); }
    public static void main(String[] args) throws Exception {
        check(args.length==4 && args[0].equals("isolated-restart"),"mode");
        var usb=UsbConnectionFactory.attachedKnxUsbDevices();
        check(usb.size()==1 && usb.iterator().next().vendorId()==0x28c2 && usb.iterator().next().productId()==0x10,"USB");
        var original=Files.readAllBytes(Path.of(args[1]));
        var tables=Files.readAllBytes(Path.of(args[2]));
        Path dest=Files.createDirectory(Path.of(args[3]));
        try(var link=new KNXNetworkLinkUsb(0x28c2,0x0010,new TPSettings(PirCycleTrial.TOOL));
            var mc=new ManagementClientImpl(link)) {
            mc.responseTimeout(Duration.ofSeconds(3));PirCycleTrial.listen(link);
            String id=PirParameters.identify(mc);
            check(id.equals(PirCycleTrial.BASE),"unexpected device");
            byte[] actual=PirParameters.capture(mc,id);
            check(Arrays.equals(actual,original) && Arrays.equals(tables,PirParameters.tables(mc)),"unexpected configuration");
            Files.write(dest.resolve("before.bin"),actual);
            Files.write(dest.resolve("before.tables"),tables);
            check(PirParameters.identify(mc).equals(id),"device changed");
            PirCycleTrial.hits.clear();
            PirBindings.log("A_RESTART_REQUEST");
            try(var d=mc.createDestination(PirCycleTrial.TARGET,false)){mc.restart(d);}
            mc.responseTimeout(Duration.ofMillis(1100));
            boolean absent=false,online=false;
            for(int i=0;i<16;i++){
                Thread.sleep(i==0?100:800);
                try(var d=mc.createDestination(PirCycleTrial.TARGET,false)){
                    byte[] dd=mc.readDeviceDesc(d,0);
                    check(Arrays.equals(dd,new byte[]{7,(byte)0xb0}),"unexpected DD0");
                    PirBindings.log("DD0 online");online=true;
                    if(absent || i>=4)break;
                } catch(KNXTimeoutException timeout){absent=true; online=false; PirBindings.log("DD0 timeout");}
            }
            PirBindings.log("TEMPORARY_ABSENCE "+(absent && online));
            mc.responseTimeout(Duration.ofSeconds(3));
            Thread.sleep(6000);
            String after=PirParameters.identify(mc);
            check(after.equals(id),"profile mismatch after restart");
            byte[] read=PirParameters.capture(mc,after);
            byte[] back=PirParameters.tables(mc);
            Files.write(dest.resolve("after.bin"),read);
            Files.write(dest.resolve("after.tables"),back);
            check(Arrays.equals(read,original) && Arrays.equals(back,tables),"configuration differs");
            PirBindings.log("ALL_BYTES_MATCH");
            PirCycleTrial.observe(30);
        }
    }
}
