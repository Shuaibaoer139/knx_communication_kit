import java.time.Instant;
import java.util.HexFormat;
import java.util.concurrent.atomic.AtomicInteger;
import tuwien.auto.calimero.*;
import tuwien.auto.calimero.cemi.CEMILData;
import tuwien.auto.calimero.link.*;
import tuwien.auto.calimero.link.medium.TPSettings;
import tuwien.auto.calimero.serial.usb.UsbConnectionFactory;

/** Sample USB-local bus status and incoming indications. Never accesses a management client. */
public final class PirPassiveAudit {
    static void log(String msg){System.out.println(Instant.now()+" "+msg);}
    static void local(String phase)throws Exception{
        var all=UsbConnectionFactory.attachedKnxUsbDevices();
        if(all.size()!=1)throw new IllegalStateException("expected one GVS USB");
        var device=all.iterator().next();
        if(device.vendorId()!=0x28c2 || device.productId()!=0x10)throw new IllegalStateException("wrong interface");
        try(var usb=UsbConnectionFactory.open(device)){
            try{log(phase+" USB_KNX_ACTIVE="+usb.isKnxConnectionActive());}
            catch(KNXException e){log(phase+" USB_KNX_STATUS_UNAVAILABLE "+e.getClass().getSimpleName());}
        }
    }
    public static void main(String[] args)throws Exception {
        local("BEFORE");
        Thread.sleep(500);
        var frames=new AtomicInteger();var groups=new AtomicInteger();var pir=new AtomicInteger();
        try(var link=new KNXNetworkLinkUsb(0x28c2,0x10,new TPSettings(PirCycleTrial.TOOL))){
            link.addLinkListener(new NetworkLinkListener(){
                public void indication(FrameEvent event){
                    frames.incrementAndGet();
                    if(event.getFrame() instanceof CEMILData frame){
                        if(frame.getDestination() instanceof GroupAddress)groups.incrementAndGet();
                        if(PirCycleTrial.TARGET.equals(frame.getSource()))pir.incrementAndGet();
                        log("DATA "+frame.getSource()+" -> "+frame.getDestination()+" "+HexFormat.of().withUpperCase().formatHex(frame.getPayload()));
                    }else log("OTHER_INDICATION");
                }
            });
            log("PASSIVE_START");
            for(int i=1;i<=7;i++){
                Thread.sleep(15000);
                if(!link.isOpen())throw new IllegalStateException("link closed");
                log("WINDOW "+(15*i)+"s indications="+frames.get()+" group="+groups.get()+" from_pir="+pir.get());
            }
        }
        Thread.sleep(500);
        local("AFTER");
    }
}
