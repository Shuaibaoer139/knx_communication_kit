import java.util.*;
import tuwien.auto.calimero.IndividualAddress;
import tuwien.auto.calimero.link.KNXNetworkLinkUsb;
import tuwien.auto.calimero.link.medium.TPSettings;
import tuwien.auto.calimero.serial.usb.Device;
import tuwien.auto.calimero.serial.usb.UsbConnectionFactory;

/** Select by physical USB VID:PID, never by a remote KNX product's mask. */
final class KitUsb {
    static final String GVS="28c2:0010", LHT="7660:0002";
    static final class SelectionError extends IllegalStateException {
        final String reason;
        SelectionError(String reason){super("KNX_USB_"+reason);this.reason=reason;}
    }
    static String id(Device d){return String.format(Locale.ROOT,"%04x:%04x",d.vendorId(),d.productId());}
    static String model(Device d){
        return switch(id(d)){case GVS->"GVS";case LHT->"LHT";default->"";};
    }
    static String configured(){
        String selector=System.getenv("KNX_KIT_USB");
        return selector==null || selector.isBlank()?"auto":selector;
    }
    static Device select(Collection<Device> attached,String selector){
        String requested=selector==null?"auto":selector.trim().toLowerCase(Locale.ROOT);
        if(requested.isEmpty())requested="auto";
        if(requested.equals("lht"))requested=LHT;
        if(requested.equals("gvs"))requested=GVS;
        boolean auto=requested.equals("auto");
        if(attached.isEmpty())throw new SelectionError("NONE");
        var matches=new ArrayList<Device>();
        for(var device:attached){
            if(model(device).isEmpty())continue;
            if(auto || requested.equals(id(device)) ||
               (!requested.contains(":") && requested.equalsIgnoreCase(device.serialNumber())))
                matches.add(device);
        }
        if(matches.isEmpty())throw new SelectionError(auto?"UNSUPPORTED":"NOT_FOUND");
        if(matches.size()!=1){
            boolean both=matches.size()==2 && !model(matches.get(0)).equals(model(matches.get(1)));
            throw new SelectionError(both?"BOTH":"MULTIPLE");
        }
        return matches.get(0);
    }
    static Device discover(String selector)throws Exception{
        return select(UsbConnectionFactory.attachedKnxUsbDevices(),selector);
    }
    static KNXNetworkLinkUsb open(IndividualAddress tool)throws Exception{
        return open(discover(configured()),tool,configured());
    }
    static KNXNetworkLinkUsb open(Device device,IndividualAddress tool,String selector)throws Exception{
        String vid=id(device);
        if(model(device).isEmpty())throw new SelectionError("UNSUPPORTED");
        System.out.println("USB|SELECTED|"+vid+"|"+model(device));
        System.out.flush();
        var settings=new TPSettings(tool);
        if(device.serialNumber()!=null && !device.serialNumber().isBlank() &&
           device.serialNumber().equalsIgnoreCase(selector) && !Set.of("auto","gvs","lht",vid).contains(selector.toLowerCase(Locale.ROOT)))
            return new KNXNetworkLinkUsb(device.serialNumber(),settings);
        if(vid.equals(LHT))return new KNXNetworkLinkUsb(LHT,settings);
        return new KNXNetworkLinkUsb(device.vendorId(),device.productId(),settings);
    }
}
