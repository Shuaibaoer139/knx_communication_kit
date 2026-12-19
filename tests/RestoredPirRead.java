import java.nio.file.*;
import java.time.Duration;
import java.util.Arrays;
import tuwien.auto.calimero.link.KNXNetworkLinkUsb;
import tuwien.auto.calimero.link.medium.TPSettings;
import tuwien.auto.calimero.mgmt.ManagementClientImpl;
import tuwien.auto.calimero.serial.usb.UsbConnectionFactory;

/** Read-only confirmation following the lab's original PIR flash restoration. */
public final class RestoredPirRead {
    public static void main(String[] args)throws Exception {
        if(args.length!=1)throw new IllegalArgumentException("output directory");
        Path folder=Files.createDirectories(Path.of(args[0]));
        try(var link=KitUsb.open(PirCycleTrial.TOOL);
            var client=new ManagementClientImpl(link)){
            client.responseTimeout(Duration.ofSeconds(4)); PirCycleTrial.listen(link);
            String info=PirParameters.identify(client);
            PirParameters.check(PirCycleTrial.BASE.equals(info),"PIR identity, state or binding changed");
            byte[] par=PirParameters.capture(client,info),tab=PirParameters.tables(client);
            Files.write(folder.resolve("pir.parameters.bin"),par,StandardOpenOption.CREATE_NEW);
            Files.write(folder.resolve("pir.tables"),tab,StandardOpenOption.CREATE_NEW);
            PirParameters.check(PirApplicationLoad.PARAM_HASH.equals(PirApplicationLoad.hash(par)) &&
                PirApplicationLoad.TABLE_HASH.equals(PirApplicationLoad.hash(tab)),"PIR snapshot mismatch");
            var data=PirApplicationLoad.image(par,tab);
            try(var bus=new PirApplicationLoad.LinkBus(client)){
                PirApplicationLoad.identity(bus);
                for(int i=1;i<=4;i++){
                    byte[] mcb=bus.prop(i,27);
                    PirParameters.check(Arrays.equals(PirApplicationLoad.control(data[i]),mcb)
                        && PirApplicationLoad.number(bus.prop(i,5))==1,"MCB mismatch");
                    PirApplicationLoad.log("RESTORED_MCB "+i+" "+PirApplicationLoad.HEX.formatHex(mcb));
                }
                PirParameters.check(PirApplicationLoad.number(bus.prop(4,6))==1,"not running");
            }
            PirApplicationLoad.log("RUNNING_OK");
            PirCycleTrial.observe(30);
            PirApplicationLoad.log("PIR_RESTORE_AND_TIMING_PASS");
        }
    }
}
