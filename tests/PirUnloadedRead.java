import java.time.Duration;
import java.util.concurrent.TimeUnit;
import tuwien.auto.calimero.link.KNXNetworkLinkUsb;
import tuwien.auto.calimero.link.medium.TPSettings;
import tuwien.auto.calimero.mgmt.ManagementClientImpl;
import tuwien.auto.calimero.serial.usb.UsbConnectionFactory;

/** Verify state across a new USB connection, without reloading the device. */
public final class PirUnloadedRead {
    static void checkState(PirApplicationLoad.Bus bus)throws Exception{
        PirApplicationLoad.identity(bus);
        for(int i=1;i<=4;i++){
            int state=PirApplicationLoad.number(bus.prop(i,5));
            PirApplicationLoad.log("INDEPENDENT_STATE "+i+" "+state);
            PirApplicationLoad.check(state==0,"NOT_UNLOADED");
        }
        int run=PirApplicationLoad.number(bus.prop(4,6));
        PirApplicationLoad.log("INDEPENDENT_RUN "+run);
        PirApplicationLoad.check(run!=1,"STILL_RUNNING");
    }
    public static void main(String[] args)throws Exception {
        var usb=UsbConnectionFactory.attachedKnxUsbDevices();
        PirApplicationLoad.check(usb.size()==1 && usb.iterator().next().vendorId()==0x28c2
            && usb.iterator().next().productId()==0x10,"USB");
        try(var link=new KNXNetworkLinkUsb(0x28c2,0x0010,new TPSettings(PirCycleTrial.TOOL));
            var mc=new ManagementClientImpl(link)){
            mc.responseTimeout(Duration.ofSeconds(4));
            PirCycleTrial.listen(link);
            try(var bus=new PirApplicationLoad.LinkBus(mc)){checkState(bus);}
            PirApplicationLoad.log("WAIT_HEARTBEAT 40");
            var hit=PirCycleTrial.hits.poll(40,TimeUnit.SECONDS);
            try(var bus=new PirApplicationLoad.LinkBus(mc)){checkState(bus);}
            PirApplicationLoad.check(hit==null,"UNEXPECTED_HEARTBEAT");
            PirApplicationLoad.log("NO_HEARTBEAT_40S");
        }
    }
}
