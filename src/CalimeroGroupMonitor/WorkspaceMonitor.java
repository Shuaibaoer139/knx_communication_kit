import java.io.PrintWriter;
import java.time.Duration;
import java.util.*;
import tuwien.auto.calimero.*;
import tuwien.auto.calimero.link.KNXNetworkLink;
import tuwien.auto.calimero.mgmt.*;

public final class WorkspaceMonitor {
    public static void main(String[] args){
        GroupOnce.serve(args,WorkspaceMonitor::lookup);
    }
    // Workspace-only requests. The legacy one-shot and --monitor protocols do not
    // accept management commands. Never write an address, property or group value here.
    static String lookup(String line,KNXNetworkLink link,PrintWriter out){
        try{
            String[] input=line.split(" ",-1);
            if(input.length!=2)return "RESULT|INVALID|address";
            if(input[0].equals("FIND")){
                if(!input[1].matches("(?:[0-9]|1[0-5])\\.(?:[0-9]|1[0-5])"))return "RESULT|INVALID|line";
                String[] pair=input[1].split("\\.");
                try(var procedures=new ManagementProceduresImpl(link)){
                    var addresses=procedures.scanNetworkDevices(Integer.parseInt(pair[0]),Integer.parseInt(pair[1]));
                    var names=new TreeSet<String>();
                    for(var a:addresses)if(a.getDevice()!=0 && a.toString().startsWith(input[1]+".") &&
                        !a.equals(link.getKNXMedium().getDeviceAddress()))names.add(a.toString());
                    return "RESULT|FOUND|"+String.join(",",names);
                }
            }
            if(!input[0].equals("IDENTIFY") && !input[0].equals("SNAPSHOT"))return "RESULT|INVALID|command";
            var a=new IndividualAddress(input[1]);
            if(!a.toString().equals(input[1]) || a.getDevice()==0 || a.equals(link.getKNXMedium().getDeviceAddress()))
                return "RESULT|INVALID|address";
            if(input[0].equals("SNAPSHOT"))return snapshot(link,a,out);
            try(var mc=new ManagementClientImpl(link);var dst=mc.createDestination(a,true)){
                mc.responseTimeout(Duration.ofSeconds(2));
                var hex=HexFormat.of().withUpperCase();
                var dd=mc.readDeviceDesc(dst,0);
                if(dd.length!=2)return "RESULT|ERROR|descriptor";
                String info="RESULT|DEVICE|"+a+"|"+hex.formatHex(dd);
                if(!hex.formatHex(dd).equals("07B0"))return info+"|||";
                String maker=optional(mc,dst,12,2);
                String app="";
                try{
                    byte[] value=mc.readProperty(dst,4,13,1,1);
                    if(value.length==5)app=hex.formatHex(value);
                }catch(KNXException unavailable){/* An unloaded application may lack PID 13. */}
                return info+"|"+app+"|"+optional(mc,dst,15,10)+"|"+optional(mc,dst,78,6)+"|"+maker;
            }
        }catch(KNXTimeoutException ex){return "RESULT|TIMEOUT|";}
        catch(IllegalStateException ex){return "RESULT|ERROR|"+ex.getMessage();}
        catch(Exception ex){return "RESULT|ERROR|"+ex.getClass().getSimpleName();}
    }
    // Limit full reads to the same product/ranges used by the commissioning path.
    // This command has no write, mode change, reset or automatic recovery step.
    static String snapshot(KNXNetworkLink link,IndividualAddress address,PrintWriter out)throws Exception{
        var p=MergedCommission.SENSOR;
        try(var mc=new ManagementClientImpl(link);var bus=new MergedCommission.Device(mc,address,p)){
            mc.responseTimeout(Duration.ofSeconds(5));
            MergedCommission.require(PirApplicationLoad.number(mc.readDeviceDesc(bus.dest,0))==0x07b0,"PROFILE_MISMATCH");
            var serial=MergedCommission.identity(bus,p);
            var result=new StringBuilder("RESULT|IMAGE|").append(address).append('|').append(p.app()).append('|').append(serial);
            byte[][] data=new byte[5][];
            for(int i=1;i<=4;i++){
                int size=bus.used(i);
                byte[] current=new byte[size];
                for(int offset=0;offset<size;offset+=48){
                    int n=Math.min(48,size-offset);
                    System.arraycopy(bus.read(i,offset,n),0,current,offset,n);
                    out.println("READING|"+i+"|"+(offset+n)+"|"+size);
                }
                MergedCommission.require(Arrays.equals(MergedCommission.control(current),bus.prop(i,27)),"READ_CRC");
                result.append('|').append(Base64.getEncoder().encodeToString(current));
                data[i]=current;
            }
            MergedCommission.require(serial.equals(MergedCommission.identity(bus,p)),"PROFILE_MISMATCH");
            MergedCommission.records(bus,new MergedCommission.Plan(data,""),"READ_CRC");
            return result.toString();
        }
    }
    static String optional(ManagementClientImpl mc,
                           Destination dst,int pid,int size)throws InterruptedException{
        try{
            byte[] value=mc.readProperty(dst,0,pid,1,1);
            if(value.length==size)return HexFormat.of().withUpperCase().formatHex(value);
        }catch(KNXException unavailable){/* not every product publishes both optional properties */}
        return "";
    }
}
