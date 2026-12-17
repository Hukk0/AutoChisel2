using System;
using System.Collections.Generic;
using AutomaticChiselling;

// Stalinka: a neoclassical Soviet apartment house of the 1940s-50s.
// X = facade length, Y = up, Z = depth; front is -Z. One internal unit = TWO voxels.
// Facade openings and partitions share the same Section geometry. No furniture is generated.
// Stairs: two equal-width flights, 2-voxel risers, nominal 4-voxel treads, 24-voxel landings.
// If half-storeys differ by one riser, integer tread depths distribute the extra run.
// Main landing walking level is plinth + floor * storeyHeight + slabThickness.
// All slabs/voids are built BEFORE stairs, so an upper slab never erases a flight.
// Floor height is rounded down to an even voxel count. Larger models may need a higher
// Max voxels setting. Bay-like entrance risalits are decorative; no historical series is claimed.
public class StalinkaGenerator : IShapeGenerator
{
    public string Name => "Stalinka";
    public string DisplayName => Lang.L("Stalinka — neoclassical house", "Сталинка — неоклассицизм");
    public string Description => Lang.L(
        "A neoclassical Stalin-era house with unfurnished flats, two-flight stairs and open entrances. The building is sized in blocks (16 voxels), details in voxels.",
        "Сталинка с квартирами без мебели, двухмаршевыми лестницами и открытыми подъездами. Размеры корпуса — в блоках (16 вокселей), детали — в вокселях.");
    private static ShapeParameter S(string id,string label,int value,int min,int max)
    {return new ShapeParameter{Id=id,Label=label,Default=value,Min=min,Max=max};}
    private static ShapeParameter C(string id,string label,bool value)
    {return new ShapeParameter{Id=id,Label=label,Default=value,Type=ParameterType.Checkbox};}
    private static ShapeParameter D(string id,string label,string value,string[] values,string[] labels)
    {return new ShapeParameter{Id=id,Label=label,Default=value,Type=ParameterType.Dropdown,DropdownValues=values,DropdownLabels=labels};}
    public ShapeParameter[] Parameters => new[]{
        S("sections",Lang.L("Entrances", "Подъездов"),2,1,36), S("sectionWidth",Lang.L("Section width X, blocks", "Ширина секции X, блоков"),32,28,1024),
        S("depth",Lang.L("Depth Z, blocks", "Глубина Z, блоков"),24,24,1024), S("floors",Lang.L("Storeys", "Этажей"),5,2,250),
        S("floorHeight",Lang.L("Storey height, voxels", "Высота этажа, вокселей"),80,64,512), S("plinth",Lang.L("Plinth height, voxels", "Высота цоколя, вокселей"),12,4,256),
        S("wall",Lang.L("Outer walls, voxels", "Наружные стены, вокселей"),4,2,16),
        D("colour",Lang.L("Facade", "Фасад"),"Ochre",new[]{"Ochre","Cream","Grey","Terracotta"},new[]{Lang.L("Light ochre", "Светлая охра"),Lang.L("Cream", "Кремовый"),Lang.L("Grey", "Серый"),Lang.L("Terracotta", "Терракота")}),
        S("rusticFloors",Lang.L("Rusticated storeys", "Этажей с рустовкой"),1,0,3),
        S("decor",Lang.L("Facade detail", "Детализация фасада"),2,0,3),
        D("roof",Lang.L("Roof", "Крыша"),"Hip",new[]{"Flat","Hip"},new[]{Lang.L("Flat with parapet", "Плоская с парапетом"),Lang.L("Low hip", "Низкая вальмовая")}),
        S("roofRise",Lang.L("Hip roof rise, voxels", "Подъём скатной крыши, вокселей"),28,8,1024),
        C("pediment",Lang.L("Pediments over the entrances", "Фронтоны над подъездами"),true),
        D("balconies",Lang.L("Balconies", "Балконы"),"Alternate",new[]{"None","Alternate","All"},new[]{Lang.L("None", "Нет"),Lang.L("On the outer window axes", "На внешних оконных осях"),Lang.L("All flat window axes", "Все квартирные оси")}),
        D("railing",Lang.L("Balcony railing", "Балконное ограждение"),"Metal",new[]{"Metal","Balustrade"},new[]{Lang.L("Metal", "Металлическое"),Lang.L("Stone balusters", "Каменные балясины")}),
        S("balconyDepth",Lang.L("Balcony depth, voxels", "Вынос балкона, вокселей"),20,12,32),
        D("glazing",Lang.L("Windows", "Окна"),"Transom",new[]{"Transom","Cross"},new[]{Lang.L("With a top transom", "С верхней фрамугой"),Lang.L("Cross frame", "Крестовой переплёт")}),
        C("interior",Lang.L("Flat partitions", "Перегородки квартир"),true),
        D("view",Lang.L("View", "Контрольный вид"),"Full",new[]{"Full","Cutaway","Stairs"},new[]{Lang.L("Whole model", "Полная модель"),Lang.L("Top storey cut open", "Разрез верхнего этажа"),Lang.L("Stairs of the first entrance only", "Только лестница первого подъезда")})
    };
    public GeneratedShape Generate(Dictionary<string,object> p)
    {return new Builder(p??new Dictionary<string,object>()).Build();}
    private sealed class Builder
    {
        private const byte Wall=1,Trim=2,Stone=3,Rust=4,Glass=5,Frame=6,Metal=7,Roof=8,Floor=9,Partition=10,Step=11,Door=12;
        private const double CellsPerFloor=3.2; // non-empty 16³ cells over one block of a storey's area, about
        private readonly Dictionary<string,object> p;
        private readonly GeneratedShape s;
        private readonly int n,m,w,d,floors,h,pl,wt,top,mid,run,half,decor;
        private readonly string view;
        private int I(string k,int v,int lo,int hi){return Math.Max(lo,Math.Min(hi,p.GetInt(k,v)));}
        public Builder(Dictionary<string,object> parameters){
            p=parameters;n=I("sections",2,1,36);m=I("sectionWidth",32,28,1024)*8;w=n*m;d=I("depth",24,24,1024)*8;
            floors=I("floors",5,2,250);h=I("floorHeight",80,64,512)/2;pl=I("plinth",12,4,256)/2;wt=I("wall",4,2,16)/2;
            top=pl+floors*h;mid=d/2;half=h/2;run=2*Math.Max(half,h-half);decor=I("decor",2,0,3);view=p.GetString("view","Full");
            if(w*2>16384)throw new ArgumentException(Lang.L("The house would be longer than 1024 blocks: fewer entrances or narrower sections.","Дом получится длиннее 1024 блоков: уменьшите число подъездов или ширину секции."));
            if(top*2>16384)throw new ArgumentException(Lang.L("The house would be higher than 1024 blocks: fewer storeys or a lower storey height.","Дом получится выше 1024 блоков: уменьшите число этажей или высоту этажа."));
            int needDepth=(2*(run+12+wt+4)+7)/8; // the stairs need this half of the depth
            if(mid<run+12+wt+4)throw new ArgumentException(string.Format(Lang.L("The stairs of such a high storey do not fit: make the house at least {0} blocks deep.","Лестница такого высокого этажа не помещается: сделайте глубину дома не меньше {0} блоков."),needDepth));
            GeneratorTools.CheckMemory(w/8.0*d/8*(floors*CellsPerFloor+3+(p.GetString("roof","Hip")=="Hip"?1:0)));
            GeneratorTools.CheckVoxelBudget(8L*(w-2*wt)*(d-2*wt)*floors);
            s=GeneratedShape.Sparse();
            byte[][] palette={new byte[]{215,190,143,255},new byte[]{235,225,204,255},new byte[]{103,101,95,255},new byte[]{171,153,125,255},new byte[]{80,111,122,255},new byte[]{221,219,205,255},new byte[]{53,60,60,255},new byte[]{73,81,80,255},new byte[]{160,143,116,255},new byte[]{214,205,182,255},new byte[]{154,153,145,255},new byte[]{96,70,49,255}};
            string color=p.GetString("colour","Ochre");
            if(color=="Cream")palette[0]=new byte[]{226,218,194,255};
            if(color=="Grey")palette[0]=new byte[]{177,182,177,255};
            if(color=="Terracotta")palette[0]=new byte[]{183,131,109,255};
            for(int i=0;i<palette.Length;i++)s.Palette[i+1]=palette[i];
        }
        private void B(int x,int y,int z,int xx,int yy,int zz,byte c){
            if(view=="Cutaway")yy=Math.Min(yy,top-h+18);
            if(xx>x&&yy>y&&zz>z)s.FillBox(x*2,y*2,z*2,xx*2,yy*2,zz*2,c);
        }
        private void Face(bool rear,int x,int y,int z,int xx,int yy,int zz,byte c){
            if(rear)B(x,y,d-zz,xx,yy,d-z,c);else B(x,y,z,xx,yy,zz,c);
        }
        // Section boundaries, core walls, room split and window centers come from these values only.
        private int Center(int e){return e*m+m/2;}
        private int Left(int e){return Center(e)-28;}
        private int Right(int e){return Center(e)+28;}
        private int RoomA(int e,bool right){return right?Right(e)+2:e*m+Math.Max(wt,2);}
        private int RoomB(int e,bool right){return right?(e+1)*m-Math.Max(wt,2):Left(e)-2;}
        private int Split(int e,bool right){return (RoomA(e,right)+RoomB(e,right))/2;}
        public GeneratedShape Build(){
            if(view=="Stairs") {
                for(int f=0;f<floors;f++) {int y=pl+f*h;B(Left(0)+2,y,mid,Right(0)-2,y+2,mid+12,Floor);}
                for(int f=0;f<floors-1;f++)Stair(0,f);
                GeneratorTools.CheckVoxelBudget(s.CountSolid());return s;
            }
            B(0,0,0,w,pl,wt,Stone);B(0,0,d-wt,w,pl,d,Stone);B(0,0,wt,wt,pl,d-wt,Stone);B(w-wt,0,wt,w,pl,d-wt,Stone);
            B(0,pl,0,w,top,wt,Wall);B(0,pl,d-wt,w,top,d,Wall);B(0,pl,wt,wt,top,d-wt,Wall);B(w-wt,pl,wt,w,top,d-wt,Wall);
            // Floor tops are always y+2. Openings contain the flights AND the half landing.
            for(int f=0;f<floors;f++){
                int y=pl+f*h;B(wt,y,wt,w-wt,y+2,d-wt,Floor);
                if(f>0)for(int e=0;e<n;e++)B(Left(e)+12,y,mid-run-12,Right(e)-2,y+2,mid,0);
            }
            for(int f=0;f<floors;f++)for(int e=0;e<n;e++){
                Plan(e,f);
                if(f<floors-1)Stair(e,f);
            }
            Decoration();
            for(int f=0;f<floors;f++)for(int e=0;e<n;e++)Facade(e,f);
            EndWindows();
            for(int e=0;e<n;e++)Entrance(e);
            MakeRoof();
            GeneratorTools.CheckVoxelBudget(s.CountSolid());return s;
        }
        private void Plan(int e,int f){
            int y=pl+f*h+2,ceiling=f==floors-1?top+3:pl+(f+1)*h,l=Left(e),r=Right(e);
            B(l,y,wt,l+2,ceiling,d-wt,Partition);B(r-2,y,wt,r,ceiling,d-wt,Partition);
            if(e>0)B(e*m-1,y,wt,e*m+1,ceiling,d-wt,Partition);
            // Doors align with the MAIN landing, never with a flight or the mid-storey landing.
            B(l-1,y,mid+2,l+3,y+26,mid+10,0);B(r-3,y,mid+2,r+1,y+26,mid+10,0);
            // Guard the slab void beside the independent entry passage on upper floors.
            if(f>0){
                int edge=l+11,far=mid-run-12;
                B(edge,y+9,far,edge+1,y+10,mid,Metal);
                for(int z=far;z<mid;z+=5)B(edge,y,z,edge+1,y+10,z+1,Metal);
                B(l+12,y+9,far-1,r-2,y+10,far,Metal);
                for(int x=l+12;x<r-2;x+=5)B(x,y,far-1,x+1,y+10,far,Metal);
            }
            if(!p.GetBool("interior",true))return;
            foreach(bool right in new[]{false,true}){
                int a=RoomA(e,right),b=RoomB(e,right),split=Split(e,right);
                // Two front rooms and two rear rooms; all four open to the private hall.
                foreach(int z in new[]{mid-1,mid+12}){
                    B(a,y,z,b,ceiling,z+1,Partition);
                    foreach(int cx in new[]{(a+split)/2,(split+b)/2})B(cx-4,y,z-1,cx+4,y+26,z+2,0);
                }
                B(split-1,y,wt,split+1,ceiling,mid-1,Partition);
                B(split-1,y,mid+13,split+1,ceiling,d-wt,Partition);
                // Separate wet room inside the rear inner room. Its cross-wall never meets an external end wall.
                int wetA=right?a:split+1,wetB=right?split-1:b;
                int wetZ=mid+35;
                B(wetA,y,wetZ,wetB,ceiling,wetZ+1,Partition);
                int door=(wetA+wetB)/2;B(door-4,y,wetZ-1,door+4,y+26,wetZ+2,0);
            }
        }
        private void Stair(int e,int f){
            int a=Left(e)+12,b=Right(e)-2,c=(a+b)/2,y=pl+f*h+2,far=mid-run;
            // Flat, full-width intermediate landing at EXACT first-flight height.
            B(a,y+half-2,far-12,b,y+half,far,Step);
            int firstSteps=half,secondSteps=h-half;
            for(int k=0;k<firstSteps;k++){
                int z1=mid-k*run/firstSteps,z0=mid-(k+1)*run/firstSteps,level=y+k+1;
                B(a,level-2,z0,c-1,level,z1,Step);
                Rail(a,level,z0,z1);Rail(c-2,level,z0,z1);
            }
            for(int k=0;k<secondSteps;k++){
                int z0=far+k*run/secondSteps,z1=far+(k+1)*run/secondSteps,level=y+half+k+1;
                B(c+1,level-2,z0,b,level,z1,Step);
                Rail(c+1,level,z0,z1);Rail(b-1,level,z0,z1);
            }
            // Side guards on the half landing; its front edge stays open to both flights.
            foreach(int edge in new[]{a,b-1}){
                B(edge,y+half+8,far-12,edge+1,y+half+9,far,Metal);
                for(int z=far-12;z<far;z+=4)B(edge,y+half,z,edge+1,y+half+9,z+1,Metal);
            }
            // Rear edge of the intermediate platform, with no bar across either route.
            B(a,y+half+8,far-12,b,y+half+9,far-11,Metal);
            for(int x=a;x<b;x+=5)B(x,y+half,far-12,x+1,y+half+9,far-11,Metal);
        }
        private void Rail(int x,int level,int z,int zz){
            B(x,level+8,z,x+1,level+9,zz,Metal);
            if(z%4<2)B(x,level,z,x+1,level+8,z+1,Metal);
        }
        private void Band(int y,int height,int outwards,byte c){
            B(-outwards,y,-outwards,w+outwards,y+height,1,c);B(-outwards,y,d-1,w+outwards,y+height,d+outwards,c);
            B(-outwards,y,0,1,y+height,d,c);B(w-1,y,0,w+outwards,y+height,d,c);
        }
        private void Decoration(){
            Band(pl-1,2,1,Trim);
            int rustic=Math.Min(floors,I("rusticFloors",1,0,3));
            if(rustic>0){
                for(int y=pl+3;y<pl+rustic*h;y+=5)Band(y,1,0,Rust);
                for(int e=0;e<n;e++)for(int x=e*m;x<(e+1)*m;x+=16)
                    for(int y=pl+3;y<pl+rustic*h;y+=10){B(x,y,0,x+1,y+5,1,Rust);B(x,y,d-1,x+1,y+5,d,Rust);}
                Band(pl+rustic*h-1,2,2,Trim);
            }
            if(decor>0){
                for(int e=0;e<n;e++)foreach(int x in new[]{e*m+2,Split(e,false)-2,Left(e)-3,Right(e),Split(e,true)-2,(e+1)*m-5}){
                    B(x,pl+rustic*h,-2,x+3,top-3,0,Trim);
                    B(x-1,top-5,-3,x+4,top-2,0,Trim);
                    B(x-1,pl+rustic*h,-3,x+4,pl+rustic*h+2,0,Trim);
                }
                Band(top-3,2,2,Trim);Band(top-1,2,3,Trim);Band(top+1,2,4,Trim);
            }
            if(decor>=2){
                for(int x=4;x<w-4;x+=6)B(x,top-6,-3,x+2,top-3,0,Trim);
                for(int z=4;z<d-4;z+=6){B(-3,top-6,z,0,top-3,z+2,Trim);B(w,top-6,z,w+3,top-3,z+2,Trim);}
            }
        }
        private void Window(int cx,int y,int width,int height,bool rear){
            int a=cx-width/2,b=a+width;
            Face(rear,a,y,-4,b,y+height,wt+1,0);
            Face(rear,a+1,y+1,0,b-1,y+height-1,1,Glass);
            Face(rear,a,y,-1,a+1,y+height,1,Frame);Face(rear,b-1,y,-1,b,y+height,1,Frame);
            Face(rear,a,y,-1,b,y+1,1,Frame);Face(rear,a,y+height-1,-1,b,y+height,1,Frame);
            Face(rear,cx,y,-1,cx+1,y+height,1,Frame);
            int transom=y+(p.GetString("glazing","Transom")=="Cross"?height/2:height*3/4);
            Face(rear,a,transom,-1,b,transom+1,1,Frame);
            Face(rear,a-2,y-2,-3,b+2,y,1,Stone);
            if(decor>0){
                Face(rear,a-2,y,-2,a-1,y+height+2,0,Trim);Face(rear,b+1,y,-2,b+2,y+height+2,0,Trim);
                Face(rear,a-2,y+height,-2,b+2,y+height+2,0,Trim);
            }
            if(decor>=3 && !rear){
                for(int x=a-3;x<b+3;x++){int rise=Math.Max(0,4-Math.Abs(x-cx)/3);Face(false,x,y+height+2+rise,-3,x+1,y+height+3+rise,0,Trim);}
            }
        }
        private void Facade(int e,int f){
            int y=pl+f*h+2,wh=h-15;
            foreach(bool right in new[]{false,true}){
                int a=RoomA(e,right),b=RoomB(e,right),split=Split(e,right);
                int[] centers={(a+split)/2,(split+b)/2};
                for(int k=0;k<2;k++){
                    int cx=centers[k],ww=Math.Min(18,(b-a)/2-12);
                    Window(cx,y+8,ww,wh,false);Window(cx,y+8,ww,wh,true);
                    string mode=p.GetString("balconies","Alternate");
                    if(f>0 && mode!="None" && (mode=="All" || (!right&&k==0)||(right&&k==1)))Balcony(cx,y,ww);
                }
            }
            int core=Center(e);
            if(f>0)Window(core,pl+f*h+10,12,h-18,false);
            Window(core,pl+f*h+10,12,h-18,true);
        }
        private void Balcony(int cx,int y,int ww){
            int a=cx-ww/2-4,b=cx+ww/2+4,depth=I("balconyDepth",20,12,32)/2;
            B(a-1,y-2,-depth-1,b+1,y,0,Trim);
            // A real opening down to the walking surface, located inside its own room.
            Window(cx+3,y,8,h-7,false);
            byte c=p.GetString("railing","Metal")=="Balustrade"?Trim:Metal;
            B(a,y+9,-depth,b,y+10,-depth+1,c);B(a,y,-depth,b,y+1,-depth+1,c);
            foreach(int x in new[]{a,b-1}){B(x,y+9,-depth,x+1,y+10,0,c);for(int z=-depth;z<0;z+=3)B(x,y,z,x+1,y+10,z+1,c);}
            for(int x=a;x<b;x+=3)B(x,y,-depth,x+1,y+10,-depth+1,c);
            B(b-1,y,-depth,b,y+10,-depth+1,c);
        }
        private void EndWindows(){
            // The two end windows sit at room centers in Z; never at hall-wall endpoints.
            int[] zs={(wt+mid-1)/2,(mid+13+d-wt)/2};
            for(int f=0;f<floors;f++)foreach(int cz in zs)foreach(bool right in new[]{false,true}){
                int x=right?w-wt:0,ext=right?w-1:0,y=pl+f*h+10,wh=h-15;
                B(x-1,y,cz-8,x+wt+1,y+wh,cz+8,0);
                B(ext,y,cz-8,ext+1,y+wh,cz+8,Frame);
                B(ext,y+1,cz-7,ext+1,y+wh-1,cz+7,Glass);
                B(ext,y,cz,ext+1,y+wh,cz+1,Frame);B(ext,y+wh*3/4,cz-8,ext+1,y+wh*3/4+1,cz+8,Frame);
                B(x-1,y-2,cz-9,x+wt+1,y,cz+9,Stone);
            }
        }
        private void Entrance(int e){
            int cx=Center(e),y=pl+2;
            Face(false,cx-8,y,-4,cx+8,y+28,wt+1,0);
            // Open entrance makes the foyer-to-side-passage route usable without removing a voxel door.
            Face(false,cx-10,y,-3,cx-8,y+30,0,Trim);Face(false,cx+8,y,-3,cx+10,y+30,0,Trim);
            Face(false,cx-10,y+28,-3,cx+10,y+31,0,Trim);
            B(cx-13,y+31,-10,cx+13,y+33,1,Stone);
            for(int k=0;k<y;k+=2)B(cx-11,0,-(y-k)-4,cx+11,Math.Min(y,k+2),0,Step);
        }
        private void MakeRoof(){
            // the walls reach the roof behind the cornice (or without one)
            B(0,top,0,w,top+3,wt,Wall);B(0,top,d-wt,w,top+3,d,Wall);B(0,top,wt,wt,top+3,d-wt,Wall);B(w-wt,top,wt,w,top+3,d-wt,Wall);
            B(-2,top+3,-2,w+2,top+5,d+2,Roof);
            if(p.GetString("roof","Hip")=="Hip"){
                int rise=I("roofRise",28,8,1024)/2;
                // ring by ring from the eaves: every ring lies at one level
                for(int k=0;-3+k<=w+2-k&&-3+k<=d+2-k;k++){
                    int x0=-3+k,x1=w+3-k,z0=-3+k,z1=d+3-k,level=top+5+k*rise/(d/2+3),cap=Math.Max(level+2,top+5+(k+1)*rise/(d/2+3)+1); // (a steep roof: the rings stay joined)
                    B(x0,level,z0,x1,cap,z0+1,Roof);B(x0,level,z1-1,x1,cap,z1,Roof);
                    B(x0,level,z0,x0+1,cap,z1,Roof);B(x1-1,level,z0,x1,cap,z1,Roof);
                }
            }else{
                Band(top+5,4,0,Trim);
            }
            for(int e=0;e<n;e++){
                int cx=Center(e),baseY=top+5,chimneyY=top+9+I("roofRise",28,8,1024)/2;
                B(cx-3,baseY,d/2-3,cx+3,chimneyY,d/2+3,Stone);B(cx-4,chimneyY,d/2-4,cx+4,chimneyY+2,d/2+4,Trim);
                if(p.GetBool("pediment",true))for(int x=cx-18;x<=cx+18;x++){
                    int height=Math.Max(0,10-Math.Abs(x-cx)/2);
                    B(x,top+3,-3,x+1,top+4+height,0,Wall);B(x,top+4+height,-4,x+1,top+6+height,0,Trim);
                }
            }
        }
    }
}
