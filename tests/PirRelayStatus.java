import java.time.*;
import tuwien.auto.calimero.*;
import tuwien.auto.calimero.link.KNXNetworkLinkUsb;
import tuwien.auto.calimero.link.medium.TPSettings;
import tuwien.auto.calimero.mgmt.*;
import tuwien.auto.calimero.serial.usb.UsbConnectionFactory;

// Read the known target exclusively. A timeout does not imply zero voltage.
public class PirRelayStatus {
    public static void main(String[] args)throws Exception {
        boolean passive=args[0].equals("listen");
        boolean state=args[0].equals("state");
        boolean series=args[0].equals("series");
        int rounds=passive||state||series?1:Integer.parseInt(args[0]);
        if(rounds<1 || rounds>30)throw new IllegalArgumentException();
        var usb=UsbConnectionFactory.attachedKnxUsbDevices();
        PirApplicationLoad.check(usb.size()==1 && usb.iterator().next().vendorId()==0x28c2 && usb.iterator().next().productId()==0x10,"USB");
        try(var link=new KNXNetworkLinkUsb(0x28c2,0x10,new TPSettings(PirCycleTrial.TOOL));
            var mc=new ManagementClientImpl(link)){
            mc.responseTimeout(Duration.ofSeconds(2));
            PirCycleTrial.listen(link);
            if(passive){
                PirApplicationLoad.log("PASSIVE_START 1.1.1 -> 0/0/1");
                PirCycleTrial.observe(30);
                return;
            }
            if(series){
                mc.responseTimeout(Duration.ofSeconds(1));
                int[][] keys={{2,5},{3,5},{4,27},{4,13},{4,5},{4,6},{1,5},{1,27},{2,27},{3,27},{0,12}};
                int current=0,seen=0;
                for(int round=0;round<45;round++){
                    boolean ready=false;
                    try(var d=mc.createDestination(PirCycleTrial.TARGET,false)){
                        String dd=PirApplicationLoad.HEX.formatHex(mc.readDeviceDesc(d,0));
                        PirApplicationLoad.log("DD0 "+dd);
                        ready="07B0".equals(dd);
                    }catch(KNXException e){PirApplicationLoad.log("NO_RESPONSE "+e.getClass().getSimpleName());}
                    if(ready){
                        seen++;
                        if(current<keys.length){
                            try(var d=mc.createDestination(PirCycleTrial.TARGET,true)){
                                while(current<keys.length){
                                    int[] op=keys[current];
                                    byte[] b=mc.readProperty(d,op[0],op[1],1,1);
                                    PirApplicationLoad.log("OBJECT "+op[0]+" PID "+op[1]+" "+PirApplicationLoad.HEX.formatHex(b));
                                    current++;
                                }
                            }catch(KNXException e){PirApplicationLoad.log("INTERRUPTED "+e.getClass().getSimpleName());}
                        }
                    }
                    while(!PirCycleTrial.hits.isEmpty())PirApplicationLoad.log("HEARTBEAT "+PirCycleTrial.hits.poll().time());
                    Thread.sleep(650+round%4*160);
                }
                PirApplicationLoad.log("RESPONSES "+seen+"/45 PROPERTIES "+current+"/"+keys.length);
                return;
            }
            if(state){
                int good=0;
                for(int[] op:new int[][]{{4,13},{4,5},{4,6},{1,5},{2,5},{3,5},{4,27},{0,12}}){
                    String what="OBJECT "+op[0]+" PID "+op[1];
                    try(var d=mc.createDestination(PirCycleTrial.TARGET,true)){
                        var data=mc.readProperty(d,op[0],op[1],1,1);
                        PirApplicationLoad.log(what+" "+PirApplicationLoad.HEX.formatHex(data));good++;
                    }catch(KNXException e){PirApplicationLoad.log(what+" unavailable "+e.getClass().getSimpleName());}
                    while(!PirCycleTrial.hits.isEmpty())PirApplicationLoad.log("HEARTBEAT "+PirCycleTrial.hits.poll().time());
                }
                PirApplicationLoad.log("RESPONSES "+good+"/8");
                return;
            }
            for(int i=0;i<rounds;i++){
                try(var d=mc.createDestination(PirCycleTrial.TARGET,false)){
                    PirApplicationLoad.log("DD0 "+PirApplicationLoad.HEX.formatHex(mc.readDeviceDesc(d,0)));
                }catch(KNXTimeoutException e){PirApplicationLoad.log("NO_RESPONSE");}
                while(!PirCycleTrial.hits.isEmpty())PirApplicationLoad.log("HEARTBEAT "+PirCycleTrial.hits.poll().time());
                if(i+1<rounds)Thread.sleep(3000);
            }
        }
    }
}
