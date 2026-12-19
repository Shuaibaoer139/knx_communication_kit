import java.nio.file.*;
import java.time.*;
import java.util.*;
import tuwien.auto.calimero.*;
import tuwien.auto.calimero.link.KNXNetworkLinkUsb;
import tuwien.auto.calimero.link.medium.TPSettings;
import tuwien.auto.calimero.mgmt.*;
import tuwien.auto.calimero.serial.usb.UsbConnectionFactory;

/** Read-only checks around a separately controlled bench relay. Never sends load or restart commands. */
public class PirPowerCheck {
    static void log(String message){PirApplicationLoad.log(message);}
    public static void main(String[] args)throws Exception{
        if(args.length!=2 || !Set.of("before","offline","after").contains(args[0]))throw new IllegalArgumentException();
        Path dir=Path.of(args[1]);
        var usb=UsbConnectionFactory.attachedKnxUsbDevices();
        PirApplicationLoad.check(usb.size()==1 && usb.iterator().next().vendorId()==0x28c2 && usb.iterator().next().productId()==0x10,"USB");
        try(var link=new KNXNetworkLinkUsb(0x28c2,0x10,new TPSettings(PirCycleTrial.TOOL));
            var mc=new ManagementClientImpl(link)){
            mc.responseTimeout(Duration.ofSeconds(3));
            if(args[0].equals("offline")){
                int misses=0;
                for(int i=0;i<3;i++){
                    log("PROBE "+(i+1)+" 1.1.1 DD0");
                    try(var d=mc.createDestination(PirCycleTrial.TARGET,false)){
                        log("STILL_ONLINE "+PirApplicationLoad.HEX.formatHex(mc.readDeviceDesc(d,0)));
                    }catch(KNXTimeoutException e){misses++;log("NO_RESPONSE "+e);}
                    if(i<2)Thread.sleep(2500);
                }
                PirApplicationLoad.check(misses==3,"OFF_NOT_CONFIRMED");
                log("OFFLINE_CONFIRMED");
                return;
            }
            Files.createDirectory(dir);
            boolean after=args[0].equals("after");
            if(after)PirCycleTrial.listen(link);
            String info=PirParameters.identify(mc);
            PirApplicationLoad.check(PirCycleTrial.BASE.equals(info),"PROFILE_CHANGED");
            Files.writeString(dir.resolve("identity.txt"),info);
            log("PROFILE_MATCH "+info);
            byte[] par=PirParameters.capture(mc,info),tables=PirParameters.tables(mc);
            Files.write(dir.resolve("parameters.bin"),par);Files.write(dir.resolve("bindings.bin"),tables);
            log("HASH "+PirApplicationLoad.hash(par)+" "+PirApplicationLoad.hash(tables));
            PirApplicationLoad.check(PirApplicationLoad.PARAM_HASH.equals(PirApplicationLoad.hash(par))
                && PirApplicationLoad.TABLE_HASH.equals(PirApplicationLoad.hash(tables)),"CONFIG_CHANGED");
            var data=PirApplicationLoad.image(par,tables);
            try(var bus=new PirApplicationLoad.LinkBus(mc)){
                PirApplicationLoad.identity(bus);
                for(int i=1;i<=4;i++){
                    byte[] mcb=bus.prop(i,27);int state=PirApplicationLoad.number(bus.prop(i,5));
                    Files.write(dir.resolve("mcb"+i+".bin"),mcb);
                    log("OBJECT "+i+" state="+state+" mcb="+PirApplicationLoad.HEX.formatHex(mcb));
                    PirApplicationLoad.check(state==1 && Arrays.equals(mcb,PirApplicationLoad.control(data[i])),"CONTROL_MISMATCH "+i);
                }
                PirApplicationLoad.check(PirApplicationLoad.number(bus.prop(4,6))==1,"NOT_RUNNING");
            }
            if(after){
                for(String name:List.of("parameters.bin","bindings.bin","identity.txt","mcb1.bin","mcb2.bin","mcb3.bin","mcb4.bin"))
                    PirApplicationLoad.check(Files.mismatch(dir.resolve(name),dir.resolveSibling("before").resolve(name))==-1,"DIFF "+name);
                log("READBACK_MATCH 4096+564");
                PirCycleTrial.observe(30);
            }
            log("PIR_READY "+args[0]);
        }
    }
}
