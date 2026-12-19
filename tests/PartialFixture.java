import java.nio.file.*;
import java.util.Arrays;
public class PartialFixture {
    public static void main(String[] args)throws Exception {
        Path dir=Path.of(args[0]);
        var baseline=PirProjectLoad.Config.load(dir.resolve("expected"));
        PirProjectLoad.check(PirApplicationLoad.hash(baseline.parameters()).equals(PirApplicationLoad.PARAM_HASH)
            && PirApplicationLoad.hash(baseline.tables()).equals(PirApplicationLoad.TABLE_HASH),"NOT_ORIGINAL");
        byte[] par=baseline.parameters().clone();
        par[1]=15;
        var fifteen=new PirProjectLoad.Config(par,baseline.tables());
        fifteen.save(dir.resolve("target"));
        Path reverse=Files.createDirectory(dir.resolveSibling("restore.plan"));
        fifteen.save(reverse.resolve("expected"));baseline.save(reverse.resolve("target"));
        for(var cfg:new PirProjectLoad.Config[]{baseline,fifteen}){
            var loaded=PirProjectLoad.Config.load(dir.resolve(cfg==baseline?"expected":"target"));
            PirProjectLoad.check(loaded.same(cfg),"WRONG_PLAN");
        }
        var sim=new PartialLoadTest.Bus(baseline.segments());
        for(var pair:Arrays.asList(new PirProjectLoad.Config[]{baseline,fifteen},new PirProjectLoad.Config[]{fifteen,baseline})){
            var old=pair[0].segments();var next=pair[1].segments();
            var ids=PirPartial.select(sim,old,next);
            PirPartial.load(sim,old,next,ids,()->{});
            PirApplicationLoad.verify(sim,next,"ROUNDTRIP_SIM");
        }
        PirProjectLoad.check(sim.touched.equals(java.util.Set.of(4)) && sim.length==2,"UNEXPECTED_SCOPE");
        System.out.println("PARTIAL_FIXTURE_PASS");
    }
}
