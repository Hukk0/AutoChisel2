using System;
using System.Collections.Generic;
using AutomaticChiselling;

// Khrushchevka: a five-storey Soviet panel house with flats and stairs.
// X = facade length, Y = up, Z = depth. Entrances face -Z.
// All dimensions below are in a 2-voxel architectural grid: 8 grid units = 1 block.
// Default body: 72 x 24 blocks; five storeys of 5 blocks each. Projections add to bounds.
// Palette indices are MATERIAL slots, not game block IDs; map them in Material Mapping.
// Glass is deliberately opaque in the preview; assign glass blocks to slots 5, 6, 7.
// Interior doors are openings, exterior doors and windows are decorative voxel models.
public class KhrushchevkaPanelGenerator : IShapeGenerator
{
    public string Name => "KhrushchevkaPanel";
    public string DisplayName => Lang.L("Khrushchevka — panel house", "Хрущёвка — панельный дом");
    public string Description => Lang.L(
        "A Soviet panel house with flats and stairs inside. The building is sized in blocks (16 voxels), details in voxels. Each entrance needs at least 20 blocks of length.",
        "Панельный дом с квартирами и лестницами внутри. Размеры корпуса — в блоках (16 вокселей), детали — в вокселях. На каждый подъезд нужно не меньше 20 блоков длины.");

    private static ShapeParameter Slider(string id, string label, int value, int min, int max)
    { return new ShapeParameter { Id = id, Label = label, Default = value, Min = min, Max = max }; }
    private static ShapeParameter Toggle(string id, string label, bool value)
    { return new ShapeParameter { Id = id, Label = label, Default = value, Type = ParameterType.Checkbox }; }
    private static ShapeParameter Choice(string id, string label, string value, string[] values, string[] labels)
    { return new ShapeParameter { Id = id, Label = label, Default = value, Type = ParameterType.Dropdown, DropdownValues = values, DropdownLabels = labels }; }

    public ShapeParameter[] Parameters => new[] {
        Slider("length", Lang.L("Facade length X, blocks", "Длина фасада X, блоков"), 72, 20, 1024),
        Slider("depth", Lang.L("Building depth Z, blocks", "Ширина корпуса Z, блоков"), 24, 18, 1024),
        Slider("floors", Lang.L("Storeys", "Этажей"), 5, 1, 250),
        Slider("entrances", Lang.L("Entrances (at least 20 blocks of length each)", "Подъездов (не менее 20 блоков длины на каждый)"), 3, 1, 51),
        Slider("floorHeight", Lang.L("Storey height, voxels", "Высота этажа, вокселей"), 80, 64, 512),
        Slider("wall", Lang.L("Wall thickness, voxels", "Толщина стен, вокселей"), 4, 4, 16),
        Slider("plinth", Lang.L("Plinth height, voxels", "Высота цоколя, вокселей"), 16, 8, 256),
        Toggle("trim", Lang.L("Plinth trim", "Обрамление цоколя"), true),
        Toggle("stone", Lang.L("Stone cladding on the ground floor", "Каменная облицовка первого этажа"), true),
        Choice("facade", Lang.L("Panel colour", "Цвет панелей"), "Warm", new[] { "Warm", "Grey", "White" }, new[] { Lang.L("Warm beige", "Тёплый бежевый"), Lang.L("Grey concrete", "Серый бетон"), Lang.L("Light panels", "Светлые панели") }),
        Slider("weathering", Lang.L("Panel variation, %", "Неоднородность панелей, %"), 25, 0, 100),
        Choice("roof", Lang.L("Roof", "Крыша"), "Flat", new[] { "Flat", "Low", "Gable" }, new[] { Lang.L("Flat with parapet", "Плоская с парапетом"), Lang.L("Low gable", "Низкая двускатная"), Lang.L("Gable", "Двускатная") }),
        Slider("overhang", Lang.L("Roof overhang, voxels", "Свес крыши, вокселей"), 8, 0, 24),
        Slider("parapet", Lang.L("Parapet height, voxels", "Высота парапета, вокселей"), 8, 0, 24),
        Toggle("vents", Lang.L("Vent shafts and grilles", "Вентиляционные шахты и решётки"), true),
        Choice("balconies", Lang.L("Balconies", "Балконы"), "Alternating", new[] { "None", "Alternating", "All", "Upper" }, new[] { Lang.L("None", "Нет"), Lang.L("Every other window axis", "Через оконную ось"), Lang.L("All flat window axes", "Все квартирные оси"), Lang.L("Two top storeys only", "Только два верхних этажа") }),
        Choice("balconySide", Lang.L("Balcony side", "Сторона балконов"), "Front", new[] { "Front", "Rear", "Both" }, new[] { Lang.L("Front facade", "Главный фасад"), Lang.L("Rear facade", "Задний фасад"), Lang.L("Both facades", "Оба фасада") }),
        Slider("balconyDepth", Lang.L("Balcony depth, voxels", "Вынос балкона, вокселей"), 24, 12, 48),
        Slider("railHeight", Lang.L("Railing height, voxels", "Высота ограждения, вокселей"), 18, 12, 26),
        Choice("rail", Lang.L("Balcony railing", "Ограждение балкона"), "Mixed", new[] { "Bars", "Solid", "Mixed" }, new[] { Lang.L("Metal bars", "Металлическая решётка"), Lang.L("Solid panels", "Сплошные панели"), Lang.L("Bars with a panel", "Решётка с панелью") }),
        Slider("enclosed", Lang.L("Glazed balconies, %", "Застеклённые балконы, %"), 15, 0, 100),
        Choice("glazing", Lang.L("Window frames", "Оконные переплёты"), "Mixed", new[] { "Uniform", "Soviet", "Mixed" }, new[] { Lang.L("Uniform", "Одинаковые"), Lang.L("With a small vent pane", "С форточкой"), Lang.L("Mixed frames and glass", "Разные рамы и стёкла") }),
        Slider("glassVariation", Lang.L("Glass tint variety, %", "Разнообразие оттенков стёкол, %"), 40, 0, 100),
        Slider("seed", Lang.L("Variation seed", "Зерно вариаций"), 17, 0, 99999),
        Toggle("openDoors", Lang.L("Entrance doors ajar", "Входные двери приоткрыты"), false),
        Toggle("interior", Lang.L("Flats, partitions and stairs", "Квартиры, перегородки и лестницы"), true),
        Toggle("furniture", Lang.L("Furniture, kitchens and bathrooms", "Мебель, кухни и санузлы"), true),
        Choice("view", Lang.L("Model / section view", "Модель / контрольный разрез"), "Full", new[] { "Full", "Cutaway" }, new[] { Lang.L("Whole building", "Полное здание"), Lang.L("No roof, top storey cut open", "Без крыши, верхний этаж в разрезе") })
    };

    // All mutable state belongs to a fresh builder: safe for concurrent preview requests.
    public GeneratedShape Generate(Dictionary<string, object> p)
    { return new Builder(p ?? new Dictionary<string, object>()).Build(); }

    private sealed class Builder
    {
        private const byte Wall=1, Panel=2, Joint=3, Frame=4, Glass=5, DarkGlass=6,
            BlueGlass=7, Stone=8, StoneLight=9, Base=10, Roof=11, Metal=12,
            Door=13, Slab=14, RailPanel=15, Floor=16, Partition=17, Stairs=18,
            Wood=19, Fabric=20, Tile=21, Porcelain=22, Light=23;
        private const double CellsPerFloor=3.2; // non-empty 16³ cells over one block of a storey's area, about
        private readonly Dictionary<string, object> p;
        private readonly GeneratedShape s;
        private readonly int w,d,n,floors,h,pl,wt,top,seed;
        private readonly int balconyDepth,railHeight,overhang;
        private readonly bool interior,furniture;
        private readonly string glazing,roof,balconies,balconySide,rail;
        

        public Builder(Dictionary<string, object> parameters)
        {
            p=parameters;
            w=I("length",72,20,1024)*8; d=I("depth",24,18,1024)*8;
            n=I("entrances",3,1,51); floors=I("floors",5,1,250);
            if(w/n<160) throw new ArgumentException(Lang.L("Make the facade longer: each entrance needs at least 20 blocks of length.", "Увеличьте длину фасада: на каждый подъезд нужно не меньше 20 блоков."));
            h=I("floorHeight",80,64,512)/2; pl=I("plinth",16,8,256)/2;
            wt=I("wall",4,4,16)/2; top=pl+floors*h;
            seed=I("seed",17,0,99999);
            balconyDepth=I("balconyDepth",24,12,48)/2;
            railHeight=I("railHeight",18,12,26)/2;
            overhang=I("overhang",8,0,24)/2;
            interior=p.GetBool("interior",true); furniture=p.GetBool("furniture",true);
            glazing=p.GetString("glazing","Mixed"); roof=p.GetString("roof","Flat");
            balconies=p.GetString("balconies","Alternating"); balconySide=p.GetString("balconySide","Front"); rail=p.GetString("rail","Mixed");
            if(top*2>16384) throw new ArgumentException(Lang.L("The house would be higher than 1024 blocks: fewer storeys or a lower storey height.", "Дом получится выше 1024 блоков: уменьшите число этажей или высоту этажа."));
            GeneratorTools.CheckMemory(w/8.0*d/8*(floors*CellsPerFloor+3));
            // Floor plates alone give a conservative early lower bound on memory use.
            GeneratorTools.CheckVoxelBudget(8L*(w-2*wt)*(d-2*wt)*floors);
            s=GeneratedShape.Sparse(); Palette();
        }
        private int I(string key,int fallback,int lo,int hi)
        { return Math.Max(lo,Math.Min(hi,p.GetInt(key,fallback))); }
        private int Hash(int a,int b,int c)
        {
            unchecked { uint v=(uint)(seed*73856093)^(uint)(a*19349663)^(uint)(b*83492791)^(uint)(c*297121507);
                v^=v>>16; v*=2246822519u; v^=v>>13; return (int)(v%100); }
        }
        private void B(int x,int y,int z,int xx,int yy,int zz,byte c)
        {
            if(xx<=x || yy<=y || zz<=z) return;
            if(p.GetString("view","Full")=="Cutaway") yy=Math.Min(yy,top-h/2);
            if(yy<=y) return;
            s.FillBox(x*2,y*2,z*2,xx*2,yy*2,zz*2,c);
        }
        private void Palette()
        {
            int[][] colors={new[]{213,203,180},new[]{198,188,166},new[]{106,111,105},new[]{229,225,210},
                new[]{91,127,142},new[]{45,62,69},new[]{130,155,160},new[]{143,133,114},new[]{174,158,130},
                new[]{65,66,62},new[]{75,76,73},new[]{53,58,59},new[]{68,84,88},new[]{157,152,139},
                new[]{174,179,170},new[]{152,115,73},new[]{213,201,176},new[]{149,151,146},new[]{103,68,43},
                new[]{94,122,105},new[]{111,149,158},new[]{229,229,216},new[]{246,211,125}};
            string facade=p.GetString("facade","Warm");
            if(facade=="Grey") { colors[0]=new[]{170,177,175};colors[1]=new[]{153,161,160}; }
            if(facade=="White") { colors[0]=new[]{222,221,209};colors[1]=new[]{204,204,194}; }
            for(int i=0;i<colors.Length;i++) s.Palette[i+1]=new byte[]{(byte)colors[i][0],(byte)colors[i][1],(byte)colors[i][2],255};
        }
        public GeneratedShape Build()
        {
            B(0,0,0,w,pl,wt,Base); B(0,0,d-wt,w,pl,d,Base);
            B(0,0,wt,wt,pl,d-wt,Base); B(w-wt,0,wt,w,pl,d-wt,Base);
            if(p.GetBool("trim",true)) {
                B(-1,pl-2,-1,w+1,pl,d+1,Slab);
                B(0,pl-2,0,w,pl,d,Base);
                B(wt,pl-2,wt,w-wt,pl,d-wt,0);
            }
            B(0,pl,0,w,top,wt,Wall); B(0,pl,d-wt,w,top,d,Wall);
            B(0,pl,wt,wt,top,d-wt,Wall); B(w-wt,pl,wt,w,top,d-wt,Wall);
            // Paint all plates and openings first; later stairs cannot be erased by a higher slab.
            for(int f=0;f<floors;f++) {
                int y=pl+f*h;
                B(wt,y+1,wt,w-wt,y+2,d-wt,Floor);
                if(interior && f>0) for(int e=0;e<n;e++) {
                    int c=(e*w/n+(e+1)*w/n)/2;
                    B(c-12,y,20,c+12,y+2,20+Math.Min(d/2-32,h+10),0);
                }
            }
            for(int f=0;f<floors;f++) {
                int y=pl+f*h;
                // A single recessed-colour course at slab level on all four elevations.
                B(0,y,0,w,y+1,1,Joint); B(0,y,d-1,w,y+1,d,Joint);
                B(0,y,0,1,y+1,d,Joint); B(w-1,y,0,w,y+1,d,Joint);
                for(int e=0;e<n;e++) Section(e,f);
                for(int k=0;k<2;k++) {
                    int cz=d*(k+1)/3;
                    Window(cz,y+12,16,h-19,k+f,2);
                    Window(cz,y+12,16,h-19,k+f,3);
                }
            }
            // End-wall panel joints, kept between the two end windows.
            for(int side=2;side<=3;side++) {
                Face(side,d/2,pl,0,d/2+1,top,1,Joint);
                Face(side,wt,pl,0,wt+1,top,1,Joint);
                Face(side,d-wt-1,pl,0,d-wt,top,1,Joint);
            }
            if(p.GetBool("stone",true)) StoneCladding();
            // Windows are repainted AFTER stone cladding so no facing blocks the openings.
            for(int f=0;f<floors;f++) for(int e=0;e<n;e++) Facade(e,f);
            for(int side=2;side<=3;side++) for(int k=0;k<2;k++) Window(d*(k+1)/3,pl+12,16,h-19,k,side);
            for(int e=0;e<n;e++) Entrance(e);
            MakeRoof();
            GeneratorTools.CheckVoxelBudget(s.CountSolid());
            return s;
        }
        // Face coordinates: u runs horizontally, v runs inward from the outside wall.
        private void Face(int side,int u,int y,int v,int uu,int yy,int vv,byte c)
        {
            if(side==0) B(u,y,v,uu,yy,vv,c);
            else if(side==1) B(u,y,d-vv,uu,yy,d-v,c);
            else if(side==2) B(v,y,u,vv,yy,uu,c);
            else B(w-vv,y,u,w-v,yy,uu,c);
        }
        private void Section(int e,int f)
        {
            int a=e*w/n,b=(e+1)*w/n,c=(a+b)/2,y=pl+f*h;
            int left=c-14,right=c+14;
            if(interior) {
                // Each entrance is a separate section, with two apartments per landing.
                B(a,y+2,wt,a+2,y+h,d-wt,Partition);
                B(b-2,y+2,wt,b,y+h,d-wt,Partition);
                B(left,y+2,wt,left+2,y+h,d-wt,Partition);
                B(right-2,y+2,wt,right,y+h,d-wt,Partition);
                // Entrance doors open into apartment hallways; no raised thresholds.
                B(left-1,y+2,d/2-4,left+3,y+25,d/2+4,0);
                B(right-3,y+2,d/2-4,right+1,y+25,d/2+4,0);
                Apartment(a+Math.Max(wt,2),left,y,false);
                Apartment(right,b-Math.Max(wt,2),y,true);
                Stairwell(left+2,right-2,y,f);
            }
            for(int side=0;side<=1;side++) {
                Face(side,a,y,0,a+1,y+h,1,Joint);
                Face(side,b-1,y,0,b,y+h,1,Joint);
                for(int k=0;k<4;k++) {
                    int lo=k<2?a:left+28,hi=k<2?left:b;
                    int index=k%2;
                    int edge=lo+(hi-lo)*index/2;
                    if(edge>a+1) Face(side,edge,y,0,edge+1,y+h,1,Joint);
                    if(Hash(e,f,k)<I("weathering",25,0,100))
                        Face(side,edge+2,y+2,0,lo+(hi-lo)*(index+1)/2-1,y+h-1,1,Panel);
                }
            }
        }
        private void Facade(int e,int f)
        {
            int a=e*w/n,b=(e+1)*w/n,c=(a+b)/2,y=pl+f*h;
            for(int side=0;side<=1;side++) {
                // Four apartment axes plus narrow staircase / service windows.
                for(int k=0;k<4;k++) {
                    int lo=k<2?a+wt:c+14,hi=k<2?c-14:b-wt;
                    int bay=(hi-lo)/2,center=lo+(2*(k%2)+1)*(hi-lo)/4;
                    int ww=Math.Min(24,bay-8),wh=h-19;
                    Window(center,y+12,ww,wh,e*13+k+f*17,side);
                    bool selected=balconies=="All" || (k==0 || k==3);
                    bool allowed=balconies!="None" && f>0 && selected;
                    if(balconies=="Upper" && f<Math.Max(1,floors-2)) allowed=false;
                    if(balconySide=="Front" && side==1 || balconySide=="Rear" && side==0) allowed=false;
                    if(allowed) Balcony(center,y,Math.Min(bay-3,ww+8),wh,side,e*31+k+f*19);
                }
                if(f>0 || side==1) Window(c,y+12,10,h-20,e+f,side);
            }
        }
        private void Window(int center,int y,int width,int height,int key,int side)
        {
            int x=center-width/2,xx=x+width;
            Face(side,x,y,-2,xx,y+height,wt+1,0);
            byte glass=Glass;
            if(Hash(key,y,side)<I("glassVariation",40,0,100)) glass=Hash(key,side,y)<50?DarkGlass:BlueGlass;
            // One thin glass plane and four frame strips, never a solid frame-filled opening.
            Face(side,x+1,y+1,1,xx-1,y+height-1,2,glass);
            Face(side,x,y,0,x+1,y+height,2,Frame); Face(side,xx-1,y,0,xx,y+height,2,Frame);
            Face(side,x,y,0,xx,y+1,2,Frame); Face(side,x,y+height-1,0,xx,y+height,2,Frame);
            int mullion=glazing=="Uniform"?center:x+width*2/3;
            Face(side,mullion,y+1,0,mullion+1,y+height-1,2,Frame);
            if(glazing!="Uniform") Face(side,mullion,y+height*2/3,0,xx-1,y+height*2/3+1,2,Frame);
            if(glazing=="Mixed" && width>=20 && Hash(key,y,side+9)<35)
                Face(side,x+width/3,y+1,0,x+width/3+1,y+height-1,2,Frame);
            Face(side,x-1,y-2,-2,xx+1,y,wt,Slab);
            Face(side,x-1,y+height,-1,xx+1,y+height+1,1,Slab);
        }
        private void Balcony(int cx,int y,int width,int wh,int side,int key)
        {
            int x=cx-width/2,xx=x+width,bd=balconyDepth;
            int bottom=y+2,railTop=bottom+railHeight;
            Face(side,x-1,y,-bd-1,xx+1,bottom,1,Slab);
            // Full-height balcony door with its sill level with the balcony walking surface.
            int doorX=cx+2;
            Face(side,doorX,bottom,-2,doorX+7,y+12+wh,wt+1,0);
            Face(side,doorX,bottom,0,doorX+1,y+12+wh,2,Frame);
            Face(side,doorX+6,bottom,0,doorX+7,y+12+wh,2,Frame);
            Face(side,doorX+1,bottom,1,doorX+6,y+12+wh-1,2,Glass);
            Face(side,doorX,bottom,0,doorX+7,bottom+1,2,Frame);
            Face(side,doorX,bottom+6,0,doorX+7,bottom+7,2,Frame);
            Face(side,doorX,y+12+wh-1,0,doorX+7,y+12+wh,2,Frame);
            // Both returns and the front rail are continuous, with posts anchored to the slab.
            Face(side,x,bottom,-bd,xx,bottom+1,-bd+1,Metal);
            Face(side,x,railTop-1,-bd,xx,railTop,-bd+1,Metal);
            foreach(int edge in new[]{x,xx-1}) {
                Face(side,edge,bottom,-bd,edge+1,bottom+1,0,Metal);
                Face(side,edge,railTop-1,-bd,edge+1,railTop,0,Metal);
                for(int z=-bd;z<0;z+=3) Face(side,edge,bottom,z,edge+1,railTop,z+1,Metal);
                Face(side,edge,bottom,-1,edge+1,railTop,0,Metal);
            }
            for(int post=x;post<xx;post+=3) Face(side,post,bottom,-bd,post+1,railTop,-bd+1,Metal);
            Face(side,xx-1,bottom,-bd,xx,railTop,-bd+1,Metal);
            if(rail!="Bars") {
                int start=rail=="Solid"?x+1:cx;
                Face(side,start,bottom+1,-bd,xx-1,railTop-2,-bd+1,RailPanel);
                if(rail=="Solid") foreach(int edge in new[]{x,xx-1}) Face(side,edge,bottom+1,-bd,edge+1,railTop-2,0,RailPanel);
            }
            if(Hash(key,y,side)<I("enclosed",15,0,100)) {
                int cap=y+h-3;
                Face(side,x,railTop,-bd,xx,cap,-bd+1,BlueGlass);
                foreach(int edge in new[]{x,xx-1}) {
                    Face(side,edge,railTop,-bd,edge+1,cap,0,BlueGlass);
                    Face(side,edge,railTop,-bd,edge+1,cap,-bd+1,Frame);
                    Face(side,edge,railTop,-1,edge+1,cap,0,Frame);
                }
                for(int post=x;post<xx;post+=6) Face(side,post,railTop,-bd,post+1,cap,-bd+1,Frame);
                Face(side,x,cap,-bd,xx,cap+1,0,Slab);
            }
        }
        private void StoneCladding()
        {
            for(int side=0;side<4;side++) {
                int length=side<2?w:d;
                for(int row=0,y=pl+2;y<pl+h-1;y+=4,row++)
                    for(int x=-(row%2)*5;x<length;x+=10) {
                        int lo=Math.Max(0,x),hi=Math.Min(length,x+9);
                        Face(side,lo,y,0,hi,Math.Min(y+3,pl+h-1),1,Hash(x,row,side)<45?StoneLight:Stone);
                    }
            }
        }
        private void Entrance(int e)
        {
            int c=(e*w/n+(e+1)*w/n)/2,y=pl+2;
            Face(0,c-7,y,-2,c+7,y+25,wt+1,0);
            Face(0,c-8,y,-1,c-7,y+26,2,Slab); Face(0,c+7,y,-1,c+8,y+26,2,Slab);
            Face(0,c-7,y+25,-1,c+7,y+27,2,Slab);
            Face(0,c-7,y,1,c+7,y+25,2,Door);
            Face(0,c-5,y+12,0,c+5,y+22,1,DarkGlass);
            Face(0,c,y,0,c+1,y+25,1,Metal);
            if(p.GetBool("openDoors",false)) {
                // the right leaf is turned inwards: one can walk in
                Face(0,c+1,y,0,c+7,y+25,wt+1,0);
                Face(0,c+6,y,1,c+7,y+25,7,Door);
                Face(0,c+5,y+12,2,c+6,y+22,6,DarkGlass);
                Face(0,c-2,y+9,-1,c-1,y+12,0,Metal);
            }
            else Face(0,c+2,y+9,-1,c+3,y+12,0,Metal);
            B(c-12,y+28,-13,c+12,y+30,2,Roof);
            B(c-3,y+26,-2,c+3,y+28,0,Light);
            // Ascending porch reaches exactly the interior ground-floor surface.
            int steps=(y+1)/2;
            for(int i=0;i<steps;i++) B(c-10,0,-(steps-i)*3-3,c+10,Math.Min(y,(i+1)*2),-3,Slab);
            B(c-10,0,-3,c+10,y,1,Slab);
        }
        private void Apartment(int a,int b,int y,bool mirror)
        {
            int lo=a+2,hi=b-2,mid=d/2,cross=mirror? a+(b-a)/3:b-(b-a)/3;
            int y0=y+2,y1=y+h;
            // Central private hall, two large rooms, kitchen and bathroom.
            foreach(int z in new[]{mid-8,mid+7}) {
                B(a,y0,z,b,y1,z+1,Partition);
                int doorA=(a+cross)/2,doorB=(cross+b)/2;
                B(doorA-3,y0,z-1,doorA+4,y0+23,z+2,0);
                B(doorB-3,y0,z-1,doorB+4,y0+23,z+2,0);
            }
            B(cross,y0,wt,cross+1,y1,mid-8,Partition);
            B(cross,y0,mid+8,cross+1,y1,d-wt,Partition);
            int serviceLo=mirror?a:cross+1,serviceHi=mirror?cross:b;
            int bathBack=mid-9,bathFront=Math.Max(wt+18,mid-38);
            B(serviceLo,y0,bathFront,serviceHi,y1,bathFront+1,Partition);
            int bathDoor=(serviceLo+serviceHi)/2;
            B(bathDoor-3,y0,bathFront-1,bathDoor+4,y0+23,bathFront+2,0);
            B(serviceLo+1,y,bathFront+1,serviceHi-1,y+2,bathBack,Tile);
            B(serviceLo+1,y,mid+9,serviceHi-1,y+2,d-wt,Tile);
            if(!furniture) return;
            int roomLo=mirror?cross+2:lo,roomHi=mirror?hi:cross-1;
            // Bedroom in the rear, sofa and low table in the front room.
            B(roomLo+3,y0,d-wt-32,Math.Min(roomLo+17,roomHi-2),y0+4,d-wt-6,Wood);
            B(roomLo+3,y0+4,d-wt-30,Math.Min(roomLo+17,roomHi-2),y0+6,d-wt-7,Fabric);
            B(roomLo+4,y0+6,d-wt-13,Math.Min(roomLo+16,roomHi-3),y0+7,d-wt-8,Porcelain);
            B(roomLo+3,y0,wt+14,roomLo+10,y0+6,wt+39,Fabric);
            B(roomLo+3,y0+6,wt+14,roomLo+5,y0+11,wt+39,Fabric);
            B(roomLo+16,y0,wt+20,roomLo+24,y0+5,wt+32,Wood);
            // Kitchen counters, inset sink, stove and refrigerator.
            B(serviceLo+2,y0,d-wt-12,serviceHi-2,y0+8,d-wt-3,Wood);
            B(serviceLo+2,y0+8,d-wt-12,serviceHi-2,y0+9,d-wt-3,Porcelain);
            B(serviceLo+4,y0+9,d-wt-10,serviceLo+10,y0+10,d-wt-5,Metal);
            for(int x=serviceHi-11;x<=serviceHi-7;x+=4) for(int z=d-wt-10;z<=d-wt-6;z+=4)
                B(x,y0+9,z,x+2,y0+10,z+2,Metal);
            B(serviceLo+2,y0,mid+14,serviceLo+9,y0+19,mid+22,Porcelain);
            // Tub rim and recessed water, toilet and washbasin.
            B(serviceLo+2,y0,bathFront+3,serviceLo+10,y0+6,bathFront+22,Porcelain);
            B(serviceLo+3,y0+3,bathFront+4,serviceLo+9,y0+6,bathFront+21,0);
            B(serviceLo+3,y0+3,bathFront+4,serviceLo+9,y0+4,bathFront+21,BlueGlass);
            B(serviceHi-8,y0,bathFront+4,serviceHi-3,y0+5,bathFront+11,Porcelain);
            B(serviceHi-8,y0+5,bathFront+4,serviceHi-3,y0+9,bathFront+6,Porcelain);
        }
        private void Stairwell(int a,int b,int y,int floor)
        {
            int middle=(a+b)/2,start=20,run=Math.Min(d/2-32,h+10),end=start+run;
            // Upper slab openings do not cut the front or intermediate landing.

            if(floor>=floors-1) return;
            int y0=y+2,half=h/2;
            B(a,y0+half-2,end,b,y0+half,end+8,Stairs);
            for(int t=0;t<run;t++) {
                int rise=(t+1)*half/run;
                B(a,y0+Math.Max(0,rise-2),start+t,middle-1,y0+rise,start+t+1,Stairs);
                int rise2=(t+1)*(h-half)/run;
                B(middle+1,y0+half+Math.Max(0,rise2-2),end-t-1,b,y0+half+rise2,end-t,Stairs);
                // Sloping handrails; occasional posts connect to their own treads.
                B(middle-2,y0+rise+8,start+t,middle-1,y0+rise+9,start+t+1,Metal);
                B(middle+1,y0+half+rise2+8,end-t-1,middle+2,y0+half+rise2+9,end-t,Metal);
                if(t%6==0) {
                    B(middle-2,y0+rise,start+t,middle-1,y0+rise+8,start+t+1,Metal);
                    B(middle+1,y0+half+rise2,end-t-1,middle+2,y0+half+rise2+8,end-t,Metal);
                }
            }
        }
        private int RoofHeight(int z)
        {
            if(roof=="Flat") return 0;
            int rise=roof=="Low"?Math.Max(4,d/18):d/5;
            return Math.Max(0,rise-(int)((long)Math.Abs(2*z+1-d)*rise/(d+2*overhang)));
        }
        private void MakeRoof()
        {
            B(-overhang,top,-overhang,w+overhang,top+2,d+overhang,Roof);
            if(roof=="Flat") {
                int parapet=I("parapet",8,0,24)/2;
                if(parapet>0) {
                    B(0,top+2,0,w,top+2+parapet,2,Base); B(0,top+2,d-2,w,top+2+parapet,d,Base);
                    B(0,top+2,0,2,top+2+parapet,d,Base); B(w-2,top+2,0,w,top+2+parapet,d,Base);
                }
                for(int x=24;x<w;x+=24) B(x,top+2,2,x+1,top+3,d-2,Base);
                for(int z=24;z<d-2;z+=24) B(2,top+2,z,w-2,top+3,z+1,Base);
            } else {
                for(int z=-overhang;z<d+overhang;z++) {
                    int rise=RoofHeight(z);
                    B(-overhang,top+2+rise,z,w+overhang,top+4+rise,z+1,Roof);
                    // Close both gable ends; no floating slopes or open triangular ends.
                    if(z>=0 && z<d) { B(0,top+2,z,wt,top+2+rise,z+1,Panel); B(w-wt,top+2,z,w,top+2+rise,z+1,Panel); }
                }
            }
            if(!p.GetBool("vents",true)) return;
            for(int e=0;e<n;e++) {
                int cx=(e*w/n+(e+1)*w/n)/2;
                int z=d/2,y=top+4+RoofHeight(z);
                B(cx-4,top+2,z-4,cx+4,y+12,z+4,Panel);
                B(cx-5,y+12,z-5,cx+5,y+14,z+5,Base);
                B(cx-2,y+9,z-5,cx+2,y+12,z+5,Metal);
                foreach(int dx in new[]{-18,18}) {
                    int vz=d/3,vy=top+4+RoofHeight(vz);
                    B(cx+dx-4,top+2,vz-3,cx+dx+4,vy+5,vz+3,Metal);
                    for(int k=0;k<3;k++) B(cx+dx-5,vy+k*2,vz-4,cx+dx+5,vy+k*2+1,vz+4,Slab);
                }
            }
        }
    }
}
