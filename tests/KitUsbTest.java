import java.util.List;
import tuwien.auto.calimero.DeviceDescriptor.DD0;
import tuwien.auto.calimero.serial.usb.Device;

public class KitUsbTest {
    static void check(boolean ok){if(!ok)throw new AssertionError();}
    static void reject(String reason,String option,Device... devices){
        try{KitUsb.select(List.of(devices),option);throw new AssertionError("expected "+reason);}
        catch(KitUsb.SelectionError e){check(e.reason.equals(reason));}
    }
    public static void main(String[] args){
        var gvs=new Device(0x28c2,0x0010,"G123","GVS","GVS");
        var lht=new Device(0x7660,2,"L456","LHT","LHT");
        var spare=new Device(0x7660,2,"L789","LHT","LHT");
        var other=new Device(0x1234,1);
        check(KitUsb.select(List.of(other,gvs),"auto")==gvs);
        check(KitUsb.select(List.of(lht),null)==lht);
        check(KitUsb.model(lht).equals("LHT") && KitUsb.model(gvs).equals("GVS"));
        for(String s:List.of("GVS","28C2:0010","G123"))check(KitUsb.select(List.of(lht,gvs),s)==gvs);
        for(String s:List.of("lht","7660:0002"))check(KitUsb.select(List.of(lht,gvs),s)==lht);
        check(KitUsb.select(List.of(lht,spare),"L789")==spare);
        reject("NONE","auto");
        reject("UNSUPPORTED","auto",other);
        reject("NOT_FOUND","7660:0002",gvs);
        reject("NOT_FOUND","28c2:0010",lht);
        reject("BOTH","auto",gvs,lht);
        reject("MULTIPLE","LHT",lht,spare);
        reject("MULTIPLE","auto",lht,spare,gvs);
        check(DD0.from(0x0518)==DD0.TYPE_5705 && DD0.from(0x07b0)==DD0.TYPE_07B0 && DD0.from(0x0012)==DD0.TYPE_0012);
        System.out.println("KIT_USB_PASS GVS LHT auto explicit duplicate absent DD0");
    }
}
