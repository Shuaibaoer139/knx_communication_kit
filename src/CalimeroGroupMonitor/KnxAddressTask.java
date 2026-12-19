import java.util.*;
import tuwien.auto.calimero.*;
import tuwien.auto.calimero.link.KNXNetworkLinkUsb;
import tuwien.auto.calimero.link.medium.TPSettings;
import tuwien.auto.calimero.mgmt.*;
import tuwien.auto.calimero.serial.usb.UsbConnectionFactory;

/** Explicit address commissioning. Never enables programming mode on its own. */
public final class KnxAddressTask {
    interface Line {
        IndividualAddress[] programming() throws Exception;
        boolean occupied(IndividualAddress a) throws Exception;
        String identity(IndividualAddress a) throws Exception;
        void set(IndividualAddress a) throws Exception;
    }
    static void check(boolean ok,String reason) { if(!ok) throw new IllegalStateException(reason); }
    static String checkTarget(Line line,IndividualAddress tool,IndividualAddress source,IndividualAddress target) throws Exception {
        check(!target.equals(source) && !target.equals(tool) && !source.equals(tool)
            && (target.getRawAddress()&255)!=0 && (source.getRawAddress()&255)!=0
            && target.getRawAddress()!=65535,"INVALID_ADDRESS");
        IndividualAddress[] found=line.programming();
        check(found.length==1 && source.equals(found[0]),"NOT_UNIQUE");
        check(!line.occupied(target),"OCCUPIED");
        String id=line.identity(source);
        check(id!=null && !id.isBlank(),"NO_ID");
        return id;
    }
    static String perform(Line line,IndividualAddress tool,IndividualAddress source,IndividualAddress target,String expected) throws Exception {
        String id=checkTarget(line,tool,source,target);
        if(expected==null) return "CHECKED|"+id;
        check(id.equals(expected),"CHANGED_DEVICE");
        IndividualAddress[] found=line.programming();
        check(found.length==1 && source.equals(found[0]),"NOT_UNIQUE");
        System.out.println("ADDRESS_WRITE|"+source+"|"+target);
        line.set(target);
        check(line.occupied(target) && id.equals(line.identity(target)) && !line.occupied(source),"NOT_CONFIRMED");
        return "CONFIRMED|"+target;
    }
    public static void main(String[] args) throws Exception {
        check(args.length==4 && (args[0].equals("check") || args[0].matches("[A-F0-9]{8,80}")),"ARGUMENTS");
        var tool=new IndividualAddress(args[1]);
        var source=new IndividualAddress(args[2]);
        var target=new IndividualAddress(args[3]);
        try(var link=KitUsb.open(tool);
            var procedures=new ManagementProceduresImpl(link);
            var client=new ManagementClientImpl(link)) {
            Line line=new Line() {
                @Override public IndividualAddress[] programming() throws Exception {return procedures.readAddress();}
                @Override public boolean occupied(IndividualAddress a) throws Exception {return procedures.isAddressOccupied(a);}
                @Override public String identity(IndividualAddress a) throws Exception {
                    var hex=HexFormat.of().withUpperCase();
                    byte[] mask;
                    try(var d=client.createDestination(a,false)){mask=client.readDeviceDesc(d,0);}
                    check(mask.length==2,"NO_ID");
                    StringBuilder id=new StringBuilder(hex.formatHex(mask));
                    try(var d=client.createDestination(a,true)){
                        int[][] fields={{12,2},{11,6},{15,10},{78,6}};
                        for(int[] f:fields){
                            byte[] data=client.readProperty(d,0,f[0],1,1);
                            check(data.length==f[1],"NO_ID");
                            id.append(hex.formatHex(data));
                        }
                    }
                    return id.toString();
                }
                @Override public void set(IndividualAddress address) throws Exception {
                    client.writeAddress(address);
                    Thread.sleep(1800);
                }
            };
            System.out.println(perform(line,tool,source,target,args[0].equals("check")?null:args[0]));
        }
    }
}
