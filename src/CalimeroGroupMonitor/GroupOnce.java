import java.io.*;
import java.nio.charset.StandardCharsets;
import java.time.Duration;
import java.util.*;
import java.util.concurrent.*;
import tuwien.auto.calimero.*;
import tuwien.auto.calimero.cemi.CEMILData;
import tuwien.auto.calimero.link.KNXNetworkLink;
import tuwien.auto.calimero.link.NetworkLinkListener;
import tuwien.auto.calimero.datapoint.StateDP;
import tuwien.auto.calimero.dptxlator.*;
import tuwien.auto.calimero.link.KNXNetworkLinkUsb;
import tuwien.auto.calimero.link.medium.TPSettings;
import tuwien.auto.calimero.process.ProcessCommunicatorImpl;
import tuwien.auto.calimero.serial.usb.UsbConnectionFactory;

/** Group operations and opt-in, read-only workspace identification. No download commands. */
public final class GroupOnce {
    record Request(GroupAddress group,String dpt,DPTXlator data,GroupAddress sending,IndividualAddress source) {}
    interface Bus {
        String read(StateDP dp)throws Exception;
        void send(GroupAddress dest,DPTXlator data)throws Exception;
    }
    static Request parse(String input)throws Exception{
        var f=input.split("\\|",-1);
        if((f.length!=4 && !(f.length==5 && f[0].equals("READ"))) || !Set.of("READ","WRITE").contains(f[0]) || !f[1].matches("\\d+/\\d+/\\d+")
                || !f[2].matches("[1-9]\\d{0,2}\\.\\d{3}"))throw new IllegalArgumentException("format");
        var ga=new GroupAddress(f[1]);
        if(ga.getRawAddress()==0)throw new IllegalArgumentException("group");
        int type=Integer.parseInt(f[2].split("\\.")[0]);
        var translator=TranslatorTypes.createTranslator(type,f[2]);
        if(f[0].equals("READ")){
            if(f.length==4 && f[3].isEmpty())return new Request(ga,f[2],null,ga,null);
            if(f.length!=5 || !f[3].matches("\\d+/\\d+/\\d+") || !f[4].matches("\\d+\\.\\d+\\.\\d+"))
                throw new IllegalArgumentException("invalid response route");
            var sending=new GroupAddress(f[3]);
            if(sending.getRawAddress()==0)throw new IllegalArgumentException("sending address");
            return new Request(ga,f[2],null,sending,new IndividualAddress(f[4]));
        }
        String value=f[3].trim();
        if(value.isEmpty()||value.contains("\n")||value.contains("\r"))throw new IllegalArgumentException("value");
        if(type==1){
            if(!value.matches("[01]"))throw new IllegalArgumentException("boolean");
            ((DPTXlatorBoolean)translator).setValue(value.equals("1"));
        }else if(Set.of(5,6,7,8,9,12,13,14,17,20).contains(type)){
            double number=Double.parseDouble(value);
            if(!Double.isFinite(number))throw new IllegalArgumentException("number");
            if(type!=9 && type!=14 && !f[2].equals("5.001") && number!=Math.rint(number))throw new IllegalArgumentException("integer");
            translator.setValue(number);
        }else translator.setValue(value);
        return new Request(ga,f[2],translator,ga,null);
    }
    // KNX reads carry no transaction id. Restrict the time window, sender, service and destination.
    static String readLinked(KNXNetworkLink link,Request req,long timeoutMs)throws Exception{
        var response=new CompletableFuture<String>();
        var listener=new NetworkLinkListener(){
            public void indication(FrameEvent event){
                if(!(event.getFrame() instanceof CEMILData frame) || !frame.getSource().equals(req.source())
                    || !(frame.getDestination().equals(req.group()) || frame.getDestination().equals(req.sending())))return;
                byte[] payload=frame.getPayload();
                if(payload.length<2 || DataUnitBuilder.getAPDUService(payload)!=0x40)return;
                try{
                    var t=TranslatorTypes.createTranslator(req.dpt());
                    byte[] value=DataUnitBuilder.extractASDU(payload);
                    if(value.length!=Math.max(1,t.getTypeSize()) || (t.getTypeSize()==0)!=(payload.length==2))return;
                    t.setData(value);
                    response.complete(frame.getSource()+" → "+frame.getDestination()+"    "+t.getValue());
                }catch(Exception invalid){ /* only a decodable response can fulfill this read */ }
            }
        };
        link.addLinkListener(listener);
        try{
            link.sendRequestWait(req.group(),Priority.LOW,DataUnitBuilder.createAPDU(0));
            return response.get(timeoutMs,TimeUnit.MILLISECONDS);
        }finally{link.removeLinkListener(listener);}
    }
    static String execute(Request req,Bus port)throws Exception{
        if(req.data()==null)return "READ|"+port.read(new StateDP(req.group(),"CO",0,req.dpt()));
        port.send(req.group(),req.data());
        return "WRITE|"+HexFormat.of().withUpperCase().formatHex(req.data().getData());
    }
    static String frame(CEMILData data,boolean confirmation){
        if(!(data.getDestination() instanceof GroupAddress))return null;
        byte[] bytes=data.getPayload();
        if(bytes.length<2)return null;
        String service=switch(DataUnitBuilder.getAPDUService(bytes)){
            case 0 -> "READ";
            case 64 -> "RESPONSE";
            case 128 -> "WRITE";
            default -> "OTHER";
        };
        String flow=confirmation?(data.isPositiveConfirmation()?"TX":"NAK"):"RX";
        return "FRAME|"+System.currentTimeMillis()+"|"+flow+"|"+service+"|"+data.getSource()+"|"+
            data.getDestination()+"|"+HexFormat.ofDelimiter(" ").withUpperCase().formatHex(bytes);
    }
    static NetworkLinkListener monitor(PrintWriter out){return monitor(out,false);}
    static NetworkLinkListener monitor(PrintWriter out,boolean includeDevice){
        return new NetworkLinkListener(){
            void record(FrameEvent event,boolean confirmation){
                if(event.getFrame() instanceof CEMILData data){
                    String message=frame(data,confirmation);
                    if(message!=null)out.println(message);
                    else if(includeDevice && data.getDestination() instanceof IndividualAddress){
                        byte[] bytes=data.getPayload();
                        if(bytes.length==0)return;
                        String service=bytes.length==1?DataUnitBuilder.decodeTPCI(bytes[0]&255,data.getDestination()):
                            DataUnitBuilder.decodeAPCI(DataUnitBuilder.getAPDUService(bytes));
                        String flow=confirmation?(data.isPositiveConfirmation()?"TX":"NAK"):"RX";
                        out.println("DEVICE_FRAME|"+System.currentTimeMillis()+"|"+flow+"|"+service.replace('|','/')+"|"+
                            data.getSource()+"|"+data.getDestination()+"|"+HexFormat.ofDelimiter(" ").withUpperCase().formatHex(bytes));
                    }
                }
            }
            public void indication(FrameEvent event){record(event,false);}
            public void confirmation(FrameEvent event){record(event,true);}
            public void linkClosed(CloseEvent event){out.println("MONITOR|CLOSED");}
        };
    }
    static String operation(Request request,ProcessCommunicatorImpl process,KNXNetworkLink link){
        try{
            var result=execute(request,new Bus(){
                public String read(StateDP dp)throws Exception{
                    return request.source()==null?process.read(dp):readLinked(link,request,5000);
                }
                public void send(GroupAddress group,DPTXlator data)throws Exception{process.write(group,data);}
            });
            return "RESULT|"+result.replace('\n',' ').replace('\r',' ');
        }catch(KNXTimeoutException | TimeoutException ex){return "RESULT|TIMEOUT|";}
        catch(Exception ex){return "RESULT|ERROR|"+ex.getClass().getSimpleName();}
    }
    interface Lookup {
        String read(String line,KNXNetworkLink link,PrintWriter out);
    }
    public static void main(String[] args){serve(args,null);}
    static void serve(String[] args,Lookup lookup){
        var out=new PrintWriter(System.out,true,StandardCharsets.UTF_8);
        try{
            var input=new BufferedReader(new InputStreamReader(System.in,StandardCharsets.UTF_8));
            boolean workspace=lookup!=null;
            boolean watch=workspace || args.length==1 && "--monitor".equals(args[0]);
            Request request;
            try{request=watch?null:parse(input.readLine());}
            catch(Exception invalid){out.println("RESULT|INVALID|"+invalid.getMessage());return;}
            try(var link=KitUsb.open(new IndividualAddress(1,0,65))){
                var process=new ProcessCommunicatorImpl(link);
                process.responseTimeout(Duration.ofSeconds(5));
                try{
                    if(!watch){out.println(operation(request,process,link));return;}
                    var listener=monitor(out);
                    link.addLinkListener(listener);
                    try{
                        out.println("MONITOR|READY");
                        for(String line;(line=input.readLine())!=null && !line.equals("QUIT");){
                            if(!link.isOpen())break;
                            if(workspace && (line.startsWith("FIND ") || line.startsWith("IDENTIFY ") || line.startsWith("SNAPSHOT "))){
                                out.println(lookup.read(line,link,out));continue;
                            }
                            Request op;
                            try{op=parse(line);}
                            catch(Exception invalid){out.println("RESULT|INVALID|"+invalid.getClass().getSimpleName());continue;}
                            out.println(operation(op,process,link));
                        }
                    }finally{link.removeLinkListener(listener);}
                }finally{process.detach();}
            }
        }
        catch(KitUsb.SelectionError ex){out.println("RESULT|USB|"+ex.reason);}
        catch(Exception ex){out.println("RESULT|ERROR|"+ex.getClass().getSimpleName());ex.printStackTrace(System.err);}
    }
}
