import java.nio.file.*;
import java.util.*;

public final class PartialComparison {
    static void require(boolean ok,String message){if(!ok)throw new AssertionError(message);}
    static class Tracking extends LoadSimulation {
        final Set<Integer> touched=new TreeSet<>(), addresses=new TreeSet<>();
        Tracking(byte[][] old){super(old,0);}
        @Override public byte[] prop(int i,int pid){
            if(i==4 && pid==6)return new byte[]{(byte)(state[4]==1?1:0)};
            return super.prop(i,pid);
        }
        @Override public void property(int i,int pid,byte[] b){
            require(b[0]!=3 || b[6]==0,"partial fill");
            touched.add(i);super.property(i,pid,b);
        }
        @Override public void write(int i,int pos,byte[] bytes){
            for(int j=0;j<bytes.length;j++){
                require(ram[i][pos+j]!=bytes[j],"unchanged byte");
                require(addresses.add(PirApplicationLoad.BASE[i]+pos+j),"duplicate write");
            }
            super.write(i,pos,bytes);
        }
    }
    static Path capture(Path root,Tracking bus,byte[][] target)throws Exception{
        Path saved=Files.createTempDirectory(root,"snapshot-");
        for(int i=1;i<=4;i++){
            Files.write(saved.resolve("mcb"+i+".bin"),bus.prop(i,27));
            if(i<=2)Files.write(saved.resolve("span"+i+".bin"),PirApplicationLoad.readAll(bus,i,Math.max(bus.ram[i].length,target[i].length)));
        }
        return saved;
    }
    static void reject(Tracking bus,byte[][] old,byte[][] next,Set<Integer> ids,Path saved,String code)throws Exception{
        try{PirPartial.prepare(bus,old,next,ids,saved);throw new AssertionError("missed "+code);}
        catch(IllegalStateException e){require(e.getMessage().startsWith(code),e.getMessage());}
        require(bus.touched.isEmpty() && bus.addresses.isEmpty(),"changed device during checks");
    }
    static void compare(Path root,Path recorded,String name)throws Exception{
        var folder=root.resolve(name+".plan");
        var original=PirProjectLoad.Config.load(folder.resolve("expected"));
        var target=PirProjectLoad.Config.load(folder.resolve("target"));
        PirProjectLoad.validatePair(original,target);
        var old=original.segments();var next=target.segments();
        var full=new LoadSimulation(old,0);
        PirApplicationLoad.program(full,next);
        PirApplicationLoad.verify(full,next,"FULL");
        var bus=new Tracking(old);
        String reference=switch(name){
            case "cycle" -> "object-4.bin";
            case "replace" -> "temporary.tables";
            case "add-alias" -> "alias.tables";
            case "remove-alias" -> "restored.tables";
            default -> null;
        };
        if(reference!=null){
            byte[] actual=Files.readAllBytes(recorded.resolve(reference));
            require(Arrays.equals(actual,name.equals("cycle")?target.parameters():target.tables()),"archive "+reference);
            System.out.println("ARCHIVE_MATCH "+name+" "+reference+" bytes="+actual.length);
        }
        if(name.equals("add-alias")){
            for(int i=1;i<=2;i++){
                byte[] data=Files.readAllBytes(recorded.resolve("table-"+i+".bin"));
                require(data.length==next[i].length && Arrays.equals(old[i],Arrays.copyOf(data,old[i].length)),"archive span");
                System.arraycopy(data,0,bus.storage[i],0,data.length);
            }
        }
        var ids=PirPartial.select(bus,old,next);
        Set<Integer> expected=switch(name){
            case "cycle"->Set.of(4);
            case "enable-rtc","disable-rtc"->Set.of(1,2,3,4);
            default->Set.of(1,2,3);
        };
        require(ids.equals(expected),"selection");
        Path saved=capture(root,bus,next);
        bus.control[1][7]^=1;reject(bus,old,next,ids,saved,"PARTIAL_STATE_CHANGED");bus.control[1][7]^=1;
        bus.ram[4][0]^=1;reject(bus,old,next,ids,saved,"BASELINE_CHANGED");bus.ram[4][0]^=1;
        if(old[1].length<next[1].length){
            bus.storage[1][old[1].length]^=1;
            reject(bus,old,next,ids,saved,"TABLE_CHANGED");
            bus.storage[1][old[1].length]^=1;
        }
        byte[][] spans=PirPartial.prepare(bus,old,next,ids,saved);
        var preview=new TreeSet<Integer>();
        String[] labels={"","ADT","AST","COT","PAR"};
        for(String line:Files.readAllLines(folder.resolve("partial-preview.txt"))){
            String[] f=line.split("\t");
            if(f.length!=7 || !f[1].startsWith("0x"))continue;
            int i=Arrays.asList(labels).indexOf(f[0]), addr=Integer.decode(f[1]);
            int pos=Integer.parseInt(f[2]),len=Integer.parseInt(f[3]);
            require(len>0 && len<=12 && addr==PirApplicationLoad.BASE[i]+pos,"preview address");
            if(pos<old[i].length)require(PirApplicationLoad.HEX.formatHex(old[i],pos,pos+len).equals(f[4]),"before");
            if(pos>=next[i].length)continue;
            require(PirApplicationLoad.HEX.formatHex(next[i],pos,pos+len).equals(f[5]),"after");
            for(int j=0;j<len;j++)if(next[i][pos+j]!=spans[i][pos+j])require(preview.add(addr+j),"overlap");
        }
        boolean[] started={false};
        PirApplicationLoad.BeforeUnload mark=()->{
            require(!started[0] && bus.touched.isEmpty(),"bad marker timing");
            started[0]=true;
        };
        try{
            PirPartial.apply(bus,spans,next,ids,()->{throw new java.util.concurrent.CancellationException();},mark);
            throw new AssertionError("cancel ignored");
        }catch(java.util.concurrent.CancellationException expectedCancel){
            require(!started[0] && bus.touched.isEmpty(),"cancel before writes");
        }
        PirPartial.apply(bus,spans,next,ids,()->{},mark);
        require(started[0],"missing marker");
        PirApplicationLoad.verify(bus,next,"PARTIAL");
        require(bus.addresses.equals(preview) && !preview.isEmpty(),"preview and write locations");
        require(bus.touched.equals(expected),"unexpected objects");
        require(Arrays.deepEquals(bus.ram,full.ram) && Arrays.deepEquals(bus.control,full.control)
            && Arrays.equals(bus.state,full.state),"full and partial differ");
        for(int i=1;i<=2;i++)if(old[i].length>next[i].length)
            require(Arrays.equals(old[i],next[i].length,old[i].length,bus.storage[i],next[i].length,old[i].length),"tail overwritten");
        System.out.println("EQUIVALENT "+name+" bytes="+preview.size()+" blocks="+bus.writes+" objects="+bus.touched);
    }
    public static void main(String[] args)throws Exception{
        for(String name:List.of("cycle","replace","add-alias","reorder","remove-alias","enable-rtc","disable-rtc"))
            compare(Path.of(args[0]),Path.of(args[1]),name);
    }
}
