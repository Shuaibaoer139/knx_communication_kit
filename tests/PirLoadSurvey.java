import java.util.*;
import tuwien.auto.calimero.*;
import tuwien.auto.calimero.link.*;
import tuwien.auto.calimero.link.medium.TPSettings;
import tuwien.auto.calimero.mgmt.*;
import tuwien.auto.calimero.serial.usb.UsbConnectionFactory;
public class PirLoadSurvey {
    public static void main(String[] args)throws Exception {
        var usb=UsbConnectionFactory.attachedKnxUsbDevices();
        PirParameters.check(usb.size()==1 && usb.iterator().next().vendorId()==0x28c2 && usb.iterator().next().productId()==0x10,"USB");
        try(var link=new KNXNetworkLinkUsb(0x28c2,0x0010,new TPSettings(PirCycleTrial.TOOL));
            var mc=new ManagementClientImpl(link)) {
            PirParameters.check(PirParameters.identify(mc).equals(PirCycleTrial.BASE),"PIR baseline");
            for(int i=1;i<=5;i++){
                int[] fields=i<4?new int[]{1,5,7,27}:new int[]{1,5,6,7,13,27};
                for(int pid:fields){
                    try(var d=mc.createDestination(PirCycleTrial.TARGET,true)){
                        byte[] b=mc.readProperty(d,i,pid,1,1);
                        System.out.println("OBJECT "+i+" PID "+pid+" "+HexFormat.of().formatHex(b));
                    } catch(KNXException e){ System.out.println("OBJECT "+i+" PID "+pid+" "+e.getClass().getSimpleName());if(pid==1)break; }
                }
            }
        }
    }
}
