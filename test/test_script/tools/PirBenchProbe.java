import java.util.*;
import java.time.Duration;
import tuwien.auto.calimero.mgmt.ManagementClientImpl;

/** Diagnostic only. Never sets programming mode or writes device data. */
public class PirBenchProbe {
    public static void main(String[] args)throws Exception{
        try(var link=KitUsb.open(PirCycleTrial.TOOL);var mc=new ManagementClientImpl(link)){
            mc.responseTimeout(Duration.ofSeconds(4));
            var line=new PirCommission.Live(mc);
            PirCommission.requireTarget(line,PirCommission.TARGET);
            System.out.println("DIAGNOSTIC target="+PirCommission.PROFILE+" programming="+line.mode(PirCommission.TARGET));
            try(var bus=new PirApplicationLoad.LinkBus(mc)){
                for(int i=1;i<=5;i++){
                    StringBuilder row=new StringBuilder("OBJECT "+i);
                    for(int pid:i<4?new int[]{1,5,7,27}:new int[]{1,5,6,7,13,27}){
                        try{row.append(" PID"+pid+"="+PirApplicationLoad.HEX.formatHex(bus.prop(i,pid)));}
                        catch(Exception e){row.append(" PID"+pid+"="+e.getClass().getSimpleName());}
                    }
                    System.out.println(row);
                }
                for(int i=1;i<=4;i++)System.out.println("HEAD "+i+" "+PirApplicationLoad.HEX.formatHex(bus.read(i,0,12)));
            }
        }
    }
}
