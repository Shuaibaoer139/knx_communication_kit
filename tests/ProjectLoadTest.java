import java.nio.file.*;
import java.util.*;
public class ProjectLoadTest {
    public static void main(String[] args)throws Exception {
        Path plans=Path.of(args[0]);
        var original=PirProjectLoad.Config.load(plans.resolve("variant-1.plan/expected"));
        for(int i=1;i<=3;i++){
            var test=PirProjectLoad.Config.load(plans.resolve("variant-"+i+".plan/target"));
            var restored=PirProjectLoad.Config.load(plans.resolve("variant-"+i+"-restore.plan/target"));
            PirProjectLoad.validatePair(original,test);
            if(!original.same(restored)||test.same(original)||test.group()!=2 || test.cycle()!=15)throw new AssertionError("plan");
            var bus=new LoadSimulation(original.segments(),0);
            PirApplicationLoad.program(bus,test.segments());
            PirApplicationLoad.verify(bus,test.segments(),"TEST");
            PirApplicationLoad.program(bus,restored.segments());
            PirApplicationLoad.verify(bus,original.segments(),"RESTORED");
            for(int n:new int[]{1,225,390}){
                var interrupt=new LoadSimulation(original.segments(),n);
                try{PirApplicationLoad.program(interrupt,test.segments());throw new AssertionError();}
                catch(IllegalStateException expected){if(!expected.getMessage().equals("SIM_INTERRUPT"))throw expected;}
                interrupt.fail=0;
                PirApplicationLoad.program(interrupt,restored.segments());
                PirApplicationLoad.verify(interrupt,original.segments(),"RECOVERY");
            }
            var cancelled=new LoadSimulation(original.segments(),0);
            try{PirApplicationLoad.program(cancelled,test.segments(),()->{
                if(cancelled.writes==112)throw new java.util.concurrent.CancellationException();
            });throw new AssertionError();}catch(java.util.concurrent.CancellationException expected){}
            PirApplicationLoad.program(cancelled,original.segments());
            PirApplicationLoad.verify(cancelled,original.segments(),"CANCEL");
            System.out.println("MATRIX_SIMULATION_PASS "+i);
        }
    }
}
