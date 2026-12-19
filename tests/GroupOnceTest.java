import java.util.*;
import java.lang.reflect.Proxy;
import java.util.concurrent.TimeoutException;
import tuwien.auto.calimero.*;
import tuwien.auto.calimero.cemi.CEMILData;
import tuwien.auto.calimero.link.*;
import tuwien.auto.calimero.GroupAddress;
import tuwien.auto.calimero.datapoint.StateDP;
import tuwien.auto.calimero.dptxlator.DPTXlator;

public class GroupOnceTest {
    static class Fake implements GroupOnce.Bus {
        int read,write;
        public String read(StateDP dp){
            if(!dp.getMainAddress().equals(new GroupAddress(0,0,3)) || !dp.getDPT().equals("9.004"))throw new AssertionError("bad read");
            read++;return "450 lux";
        }
        public void send(GroupAddress ga,DPTXlator data){
            if(!ga.equals(new GroupAddress(0,1,2)))throw new AssertionError("bad write");
            write++;
        }
    }
    static class FakeLink {
        NetworkLinkListener handler;
        int sends;
        byte[] valid;
        boolean alias;
        void response(int device,int ga,byte[] data){
            handler.indication(new FrameEvent(this,new CEMILData(CEMILData.MC_LDATA_IND,new IndividualAddress(1,1,device),
                new GroupAddress(0,0,ga),data,Priority.LOW)));
        }
        final KNXNetworkLink link=(KNXNetworkLink)Proxy.newProxyInstance(getClass().getClassLoader(),
            new Class<?>[]{KNXNetworkLink.class},(self,method,params)->{
                switch(method.getName()){
                    case "addLinkListener" -> handler=(NetworkLinkListener)params[0];
                    case "removeLinkListener" -> {if(handler!=params[0])throw new AssertionError();handler=null;}
                    case "sendRequestWait" -> {
                        if(!params[0].equals(new GroupAddress(0,0,2)) ||
                            !Arrays.equals((byte[])params[2],new byte[]{0,0}))throw new AssertionError("wrong requested GA or APDU");
                        sends++;
                        response(2,1,new byte[]{0,65});
                        response(1,3,new byte[]{0,65});
                        response(1,2,new byte[]{0,(byte)129});
                        response(1,1,new byte[]{0,64,1,2,3});
                        if(valid!=null)response(1,alias?2:1,valid);
                    }
                    default -> throw new AssertionError(method.getName());
                }
                return null;
            });
    }
    static void aliases()throws Exception{
        var fake=new FakeLink();
        var read=GroupOnce.parse("READ|0/0/2|1.001|0/0/1|1.1.1");
        try{GroupOnce.readLinked(fake.link,read,10);throw new AssertionError("accepted unrelated telegram");}
        catch(TimeoutException expected){if(fake.handler!=null)throw new AssertionError("listener leak");}
        fake.valid=new byte[]{0,65};
        String first=GroupOnce.readLinked(fake.link,read,100);
        if(!first.startsWith("1.1.1 → 0/0/1") || !first.endsWith("on"))throw new AssertionError(first);
        fake.alias=true;fake.valid=new byte[]{0,64,1,(byte)194};
        var lux=GroupOnce.parse("READ|0/0/2|7.013|0/0/1|1.1.1");
        String second=GroupOnce.readLinked(fake.link,lux,100);
        if(!second.startsWith("1.1.1 → 0/0/2") || !second.contains("450") || fake.handler!=null || fake.sends!=3)throw new AssertionError(second);
        System.out.println("ALIAS_READ_PASS "+first+" / "+second+" / wrong source, address, write and length rejected");
    }
    public static void main(String[] args)throws Exception{
        var src=new IndividualAddress(1,1,1);
        var ga=new GroupAddress(0,1,38);
        var capture=new java.io.StringWriter();
        var monitor=GroupOnce.monitor(new java.io.PrintWriter(capture,true));
        for(var apdu:List.of(new byte[]{0,0},new byte[]{0,65},new byte[]{0,(byte)129})){
            monitor.indication(new FrameEvent(monitor,new CEMILData(CEMILData.MC_LDATA_IND,src,ga,apdu,Priority.LOW)));
        }
        monitor.confirmation(new FrameEvent(monitor,new CEMILData(CEMILData.MC_LDATA_CON,src,ga,new byte[]{0,(byte)129},Priority.LOW)));
        if(GroupOnce.frame(new CEMILData(CEMILData.MC_LDATA_IND,src,new IndividualAddress(1,0,65),new byte[]{0,0},Priority.LOW),false)!=null)
            throw new AssertionError("individual frame");
        String log=capture.toString();
        for(String item:List.of("|RX|READ|1.1.1|0/1/38|00 00","|RX|RESPONSE|1.1.1|0/1/38|00 41","|RX|WRITE|1.1.1|0/1/38|00 81","|TX|WRITE|1.1.1|0/1/38|00 81"))
            if(!log.contains(item))throw new AssertionError(log);
        System.out.println("GROUP_MONITOR_FRAME_PASS");
        aliases();
        Fake bus=new Fake();
        if(!GroupOnce.execute(GroupOnce.parse("READ|0/0/3|9.004|"),bus).equals("READ|450 lux"))throw new AssertionError();
        for(var entry:Map.of("1.017|1","01","1.001|0","00","5.001|50","80","9.001|20","07D0","7.013|450","01C2","20.102|3","03").entrySet()){
            var got=GroupOnce.execute(GroupOnce.parse("WRITE|0/1/2|"+entry.getKey()),bus);
            if(!got.equals("WRITE|"+entry.getValue()))throw new AssertionError(entry+" got "+got);
        }
        for(var bad:new String[]{"WRITE|0/1/2|1.001|bad","WRITE|0/1/2|9.001|NaN","READ|0/0/0|1.001|","WRITE|0/1/2|5.001|110","WRITE|0/1/2|1.001|0|1","WRITE|0/1/2|7.013|-1"}){
            try{GroupOnce.parse(bad);throw new AssertionError("accepted "+bad);}catch(Exception expected){}
        }
        if(bus.read!=1 || bus.write!=6)throw new AssertionError();
        System.out.println("GROUP_ONCE_PASS mock read + 6 encoded writes + rejects, no interface");
    }
}
