import java.time.Duration;
import java.util.*;
import tuwien.auto.calimero.*;
import tuwien.auto.calimero.link.KNXNetworkLinkUsb;
import tuwien.auto.calimero.link.medium.TPSettings;
import tuwien.auto.calimero.mgmt.ManagementClientImpl;
import tuwien.auto.calimero.serial.usb.UsbConnectionFactory;

/** Diagnostic samples during start-up, never interpreted as a whole-image verification. */
public final class PirBootTrace {
    static void log(String s){PirApplicationLoad.log(s);}
    public static void main(String[] args)throws Exception{
        var usb=UsbConnectionFactory.attachedKnxUsbDevices();
        PirApplicationLoad.check(usb.size()==1 && usb.iterator().next().vendorId()==0x28c2 && usb.iterator().next().productId()==0x10,"USB");
        try(var link=new KNXNetworkLinkUsb(0x28c2,0x10,new TPSettings(PirCycleTrial.TOOL));
            var mc=new ManagementClientImpl(link)){
            mc.responseTimeout(Duration.ofSeconds(1));
            PirCycleTrial.listen(link);
            long start=System.nanoTime();
            int count=0,good=0,pos=0;
            int[][] fields={{4,13},{4,7},{0x2298,12},{0x1002,4},{0x157c,6},{0x206e,4},
                {4,6},{4,5},{1,5},{2,5},{3,5},{4,27},{1,27},{2,27},{3,27}};
            log("START_SAMPLING");
            while(System.nanoTime()-start<115_000_000_000L){
                boolean ok=false;
                count++;
                try(var d=mc.createDestination(PirCycleTrial.TARGET,false)){
                    String dd=PirApplicationLoad.HEX.formatHex(mc.readDeviceDesc(d,0));
                    log("DD0 "+dd);
                    ok="07B0".equals(dd);
                }catch(KNXException e){log("NO_RESPONSE "+e.getClass().getSimpleName());}
                if(ok){
                    good++;
                    if(pos<fields.length){
                        try(var d=mc.createDestination(PirCycleTrial.TARGET,true)){
                            while(pos<fields.length){
                                int a=fields[pos][0],b=fields[pos][1];
                                byte[] value=a>4?mc.readMemory(d,a,b):mc.readProperty(d,a,b,1,1);
                                String data=PirApplicationLoad.HEX.formatHex(value);
                                log((a>4?"SAMPLE "+Integer.toHexString(a):"OBJECT "+a+" PID "+b)+" "+data);
                                if(pos==0)PirApplicationLoad.check(data.equals("0337008100"),"application");
                                if(pos==1)PirApplicationLoad.check(PirApplicationLoad.number(value)==0x2298,"pointer");
                                pos++;
                            }
                        }catch(KNXException e){log("INTERRUPTED "+e.getClass().getSimpleName());}
                    }
                }
                while(!PirCycleTrial.hits.isEmpty())log("HEARTBEAT "+PirCycleTrial.hits.poll().time());
                Thread.sleep(500+count%5*100);
            }
            log("SUMMARY DD0="+good+"/"+count+" fields="+pos+"/"+fields.length);
        }
    }
}
