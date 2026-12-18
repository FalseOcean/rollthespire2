#version 450
#extension GL_EXT_shader_explicit_arithmetic_types_int64 : require
#extension GL_ARB_gpu_shader_fp64 : require
layout(local_size_x=32) in;
layout(set=0,binding=0,std430) readonly buffer Inputs { uint64_t inputWords[]; };
layout(set=0,binding=1,std430) buffer Outputs { uint results[]; };
layout(set=0,binding=2,std430) readonly buffer Config {
    uint configWords[];
};
layout(set=0,binding=3,std430) readonly buffer Transitions { uint transitions[]; };
// Transport specializes only storage dimensions; query semantics stay in uploaded transitions.
#define STATE_WORDS 16
#define RT2_MAP_CHILD_SHUFFLE 0
// Source-matched topology + Assignment Round1. CPU provides the exact target-draw RNG prefix.
// Six vanilla SP Act1/2/3 x ordinary/Swarming laws; Full Final and Exact own truth.
// The grid has seven columns. One word stores both seven-bit edge
// masks, occupancy, and the three-bit assigned room for each node.
uint nodes[119], candidate[119], queue[64];
const uint present=1u<<14u;
uint children(uint node){return nodes[node]&127u;}
uint incoming(uint node){return (nodes[node]>>7u)&127u;}
uint room_at(uint node){return nodes[node]>>15u;}
void assign_room(uint node,uint type){nodes[node]=(nodes[node]&32767u)|(type<<15u);}
// Edges join consecutive rows. Keep joint route states for only two rows.
uint routeStates[14 * STATE_WORDS];
int scalar[14], propertyValues[27];
uint head, queued, restTarget, unknownTarget, eliteTarget, height, boss;
uint64_t s0,s1,s2,s3;
/*__RT2_XOSHIRO_ROTATE45__*/
uint64_t rol(uint64_t x,uint k){return (x<<k)|(x>>(64u-k));}
uint64_t draw_raw(){
    uint64_t result=rol(s1*uint64_t(5),7u)*uint64_t(9),t=s1<<17u;
    s2^=s0;s3^=s1;s1^=s2;s0^=s3;s2^=t;s3=rt2_rotate_left45_split32(s3);
    return result;
}
uint draw(uint upper){return uint(double(draw_raw()>>11u)*double(1.1102230246251565e-16)*double(upper));}
#if RT2_MAP_CHILD_SHUFFLE
uint64_t splitmix(inout uint64_t seed){
    seed+=0x9e3779b97f4a7c15ul;
    uint64_t z=(seed^(seed>>30u))*0xbf58476d1ce4e5b9ul;
    z=(z^(z>>27u))*0x94d049bb133111ebul;
    return z^(z>>31u);
}
u64vec4 fork_shuffle(){
    uint64_t seed=draw_raw();
    u64vec4 parent=u64vec4(s0,s1,s2,s3);
    s0=splitmix(seed);s1=splitmix(seed);s2=splitmix(seed);s3=splitmix(seed);
    return parent;
}
void restore_parent(u64vec4 parent){s0=parent.x;s1=parent.y;s2=parent.z;s3=parent.w;}
#endif
void edge(uint p,uint c){nodes[p]|=1u<<(c%7u);nodes[c]|=1u<<(7u+p%7u);}
uint create(uint col,uint row){uint n=row*7u+col;nodes[n]|=present;return n;}
uint nextColumn(uint n){
    // Fisher-Yates on [-1, 0, 1]. The first swap chooses the last entry;
    // the second swap chooses which of the other two comes first.
#if RT2_MAP_CHILD_SHUFFLE
    // The parent advances exactly once. Only b and a^b^c feed the first
    // two xoshiro outputs, so neither d nor the rest of the child is needed.
    uint64_t child=draw_raw();
    uint64_t a=splitmix(child);
    uint64_t b=splitmix(child);
    uint64_t c=splitmix(child);
    uint last=uint(double((rol(b*5ul,7u)*9ul)>>11u)*double(1.1102230246251565e-16)*3.0);
    uint j=uint((rol((a^b^c)*5ul,7u)*9ul)>>63u);
#else
    uint last=draw(3u);
    uint j=draw(2u);
#endif
    int left=last==0u?1:-1, middle=last==1u?1:0;
    int col=int(n%7u);
    for(int i=0;i<2;i++){
        int step=uint(i)==j?middle:left;
        int target=clamp(col+step,0,6);
        // An absent neighbour has no outgoing edges. Crossing the reverse
        // edge is the only forbidden move; straight ahead is always legal.
        if(target==col||(children(uint(int(n)+target-col))&(1u<<uint(col)))==0u)return uint(target);
    }
    return uint(col); // both diagonals crossed, leaving the vertical step
}
void topology(){
    uint first=99u;
    for(uint attempt=0u;attempt<7u;attempt++){
        uint col;do{col=draw(7u);}while(attempt==1u&&col==first);
        if(attempt==0u)first=col;
        uint current=create(col,1u);
        for(uint row=1u;row<height;row++){
            uint next=nextColumn(current),child=create(next,row+1u);edge(current,child);current=child;
        }
    }
    for(uint col=0u;col<7u;col++){
        if((nodes[height*7u+col]&present)!=0u)edge(height*7u+col,boss);
        if((nodes[7u+col]&present)!=0u)edge(3u,7u+col);
    }
}
#if RT2_MAP_CHILD_SHUFFLE
// Four possible priority types share the same parents, children and siblings.
// Inspect each neighbour once; a bit in this mask rules out that room type.
uint blocked_types(uint node){
    uint row=node/7u, siblings=0u, adjacent=0u;
    uint bits=incoming(node);
    while(bits!=0u){
        uint col=uint(findLSB(bits));bits&=bits-1u;
        uint parent=(row-1u)*7u+col;
        adjacent|=1u<<room_at(parent);
        siblings|=children(parent);
    }
    bits=children(node);
    while(bits!=0u){
        uint col=uint(findLSB(bits));bits&=bits-1u;
        adjacent|=1u<<room_at((row+1u)*7u+col);
    }
    uint blocked=adjacent&((1u<<2u)|(1u<<4u)|(1u<<6u));
    if(row<5u||row>=height-2u)blocked|=1u<<4u;
    if(row<6u)blocked|=1u<<6u;
    // The candidate itself is still unassigned, so its bit is harmless.
    while(siblings!=0u){
        uint col=uint(findLSB(siblings));siblings&=siblings-1u;
        blocked|=1u<<room_at(row*7u+col);
    }
    return blocked;
}
#else
bool valid(uint node,uint type){
    uint row=node/7u;
    if(type==4u&&row>=height-2u)return false;
    if((type==4u&&row<(RT2_MAP_CHILD_SHUFFLE==1?5u:6u))||(type==6u&&row<6u))return false;
    bool adjacent=type==2u||type==3u||type==4u||type==6u;
    if(adjacent){
        uint bits=incoming(node);while(bits!=0u){uint col=uint(findLSB(bits));bits&=bits-1u;if(room_at((row-1u)*7u+col)==type)return false;}
        bits=children(node);while(bits!=0u){uint col=uint(findLSB(bits));bits&=bits-1u;if(room_at((row+1u)*7u+col)==type)return false;}
    }
    if(type==1u||type==2u||type==4u||type==5u||type==6u){
        uint bits=incoming(node);while(bits!=0u){
            uint col=uint(findLSB(bits));bits&=bits-1u;
            uint sib=children((row-1u)*7u+col)&~(1u<<(node%7u));
            while(sib!=0u){uint sc=uint(findLSB(sib));sib&=sib-1u;if(room_at(row*7u+sc)==type)return false;}
        }
    }return true;
}
#endif
uint candidates(uint type,bool modify){
    uint c=0u;
    for(uint col=0u;col<7u;col++)for(uint row=1u;row<=height;row++){
        uint n=row*7u+col;
        if((nodes[n]&present)!=0u&&room_at(n)==type&&(!modify||(row!=1u&&row!=height&&row!=height-6u)))candidate[c++]=n;
    }
#if RT2_MAP_CHILD_SHUFFLE
    u64vec4 parent=fork_shuffle();
#endif
    for(int i=int(c)-1;i>0;i--){uint j=draw(uint(i+1));uint t=candidate[i];candidate[i]=candidate[j];candidate[j]=t;}
#if RT2_MAP_CHILD_SHUFFLE
    restore_parent(parent);
#endif
    return c;
}
void enqueue(uint type){queue[(head+queued)&63u]=type;queued++;}
void assign(){
    for(uint col=0u;col<7u;col++){
        if((nodes[height*7u+col]&present)!=0u)assign_room(height*7u+col,4u);
        if((nodes[(height-6u)*7u+col]&present)!=0u)assign_room((height-6u)*7u+col,3u);
        if((nodes[7u+col]&present)!=0u)assign_room(7u+col,5u);
    }
    uint c=candidates(0u,false);
#if RT2_MAP_CHILD_SHUFFLE
    // Newer maps remove the first legal entry without rotating the queue.
    // Copies of a kind are contiguous and all test the same node.
    uint rest=restTarget, shops=3u, elites=eliteTarget, unknown=unknownTarget;
    for(uint i=0u;i<c;i++){
        uint node=candidate[i];
        uint blocked=blocked_types(node);
        if(rest!=0u && (blocked&(1u<<4u))==0u){assign_room(node,4u);rest--;}
        else if(shops!=0u && (blocked&(1u<<2u))==0u){assign_room(node,2u);shops--;}
        else if(elites!=0u && (blocked&(1u<<6u))==0u){assign_room(node,6u);elites--;}
        else if(unknown!=0u && (blocked&(1u<<1u))==0u){assign_room(node,1u);unknown--;}
        if((rest|shops|elites|unknown)==0u)break;
    }
#else
    // Older maps rotate invalid entries to the back.
    head=0u;queued=0u;
    for(uint i=0u;i<restTarget;i++)enqueue(4u);
    for(uint i=0u;i<3u;i++)enqueue(2u);
    for(uint i=0u;i<eliteTarget;i++)enqueue(6u);
    for(uint i=0u;i<unknownTarget;i++)enqueue(1u);
    for(uint i=0u;i<c&&queued>0u;i++){
        uint node=candidate[i],attempts=queued;
        for(uint j=0u;j<attempts;j++){
            uint type=queue[head];head=(head+1u)&63u;queued--;
            if(valid(node,type)){assign_room(node,type);break;}
            enqueue(type);
        }
    }
#endif
    // The checkpoint skips fill and Start/Boss stamping; RNG remains Round1.
}
// Each bit represents one joint automaton state reached by a concrete route.
// Union at merges retains alternative routes without combining their progress.
uint routeMatch(uint transitionOffset,uint wordCount,uint acceptState){
    const uint rowWords=7u*STATE_WORDS;
    for(uint n=0u;n<rowWords;n++)routeStates[n]=0u;
    routeStates[3u*STATE_WORDS]=1u;
    uint currentBase=0u,nextBase=rowWords;
    for(uint row=0u;row<=height;row++){
        // Clear the destination once per row, before merging all parents.
        // This also resets wider retained specializations between drawings.
        for(uint n=0u;n<rowWords;n++)routeStates[nextBase+n]=0u;
        for(uint parentCol=0u;parentCol<7u;parentCol++){
            uint node=row*7u+parentCol,edges=children(node);
            while(edges!=0u){
                uint col=uint(findLSB(edges));edges&=edges-1u;
                uint childRow=row+1u,child=childRow*7u+col;
                bool countable=childRow!=1u&&childRow!=height-6u&&childRow!=height&&child!=boss;
                uint room=room_at(child);
                // Fill projection is candidate-only: never mutate the room type or RNG.
                if(room==0u)room=5u;
                for(uint word=0u;word<wordCount;word++){
                    uint remaining=routeStates[currentBase+parentCol*STATE_WORDS+word];
                    while(remaining!=0u){
                        uint bit=uint(findLSB(remaining));remaining&=remaining-1u;
                        uint state=word*32u+bit;
                        uint next=countable?transitions[transitionOffset+state*9u+room]:state;
                        routeStates[nextBase+col*STATE_WORDS+(next>>5u)]|=1u<<(next&31u);
                    }
                }
            }
        }
        uint previousBase=currentBase;currentBase=nextBase;nextBase=previousBase;
    }
    // Completion must have a Start-to-Boss witness, including absorbing acceptance.
    return uint((routeStates[currentBase+(boss%7u)*STATE_WORDS+(acceptState>>5u)]&(1u<<(acceptState&31u)))!=0u);
}
// Independent MIN/MAX facts over complete Start-to-Boss routes. Each metric
// owns its own DP; extrema never borrow a drawing witness or each other's path.
// Fixed Monster/Rest participate here, while routeMatch excludes fixed rooms.
int propertyValue(uint metric){
    // A node reads only the next row. The descending traversal writes
    // every reachable child before its parent, including the boss.
    scalar[boss%14u]=0;
    bool maximum=metric>=4u&&metric<8u;
    uint roomTypes[4]=uint[4](5u,6u,4u,1u);
    uint target=roomTypes[metric%4u];
    for(int position=int(boss)-1;position>=3;position--){
        uint node=uint(position);
        if((nodes[node]&present)==0u)continue;
        uint edges=children(node);int aggregate=-1;
        while(edges!=0u){
            uint col=uint(findLSB(edges));edges&=edges-1u;
            uint child=(node/7u+1u)*7u+col;
            int suffix=scalar[child%14u];if(suffix<0)continue;
            aggregate=aggregate<0?suffix:maximum?max(aggregate,suffix):min(aggregate,suffix);
        }
        if(aggregate<0){scalar[node%14u]=-1;continue;}
        uint room=room_at(node);
        if(room==0u)room=5u; // read-only candidate projection, no RNG/type mutation
        if(node==3u)scalar[node%14u]=aggregate;
        else if(metric==8u)scalar[node%14u]=room==5u?aggregate+1:0;
        else scalar[node%14u]=aggregate+int(room==target);
    }
    return scalar[3];
}
void main(){
    uint i=gl_GlobalInvocationID.x;
    uint count=configWords[0],actCount=configWords[1],propertyCount=configWords[2];
    if(i>=count)return;
    uint propertyBase=4u+actCount*4u,drawingBase=propertyBase+propertyCount*4u;
    for(uint act=0u;act<actCount;act++){
        // Same root, separately derived act-specific prefixes. Assignment runs
        // once per needed Act for every property and independent drawing there.
        uint inputBase=(i*actCount+act)*5u;
        s0=inputWords[inputBase];s1=inputWords[inputBase+1u];s2=inputWords[inputBase+2u];s3=inputWords[inputBase+3u];
        uint targets=uint(inputWords[inputBase+4u]);
        restTarget=targets&15u;unknownTarget=targets>>4u&15u;eliteTarget=targets>>8u&15u;
        height=targets>>16u&255u;boss=(height+1u)*7u+3u;
        for(uint n=0u;n<119u;n++)nodes[n]=0u;
        nodes[3]|=present;nodes[boss]|=present;topology();assign();
        uint descriptor=4u+act*4u,metrics=configWords[descriptor];
        while(metrics!=0u){
            uint metric=uint(findLSB(metrics));metrics&=metrics-1u;
            int value=propertyValue(metric);
            if(value<0)return;
            propertyValues[act*9u+metric]=value;
        }
        uint firstDrawing=configWords[descriptor+1u],drawingCount=configWords[descriptor+2u];
        for(uint drawing=0u;drawing<drawingCount;drawing++){
            uint entry=drawingBase+(firstDrawing+drawing)*4u;
            if(routeMatch(configWords[entry],configWords[entry+2u],configWords[entry+3u])==0u)return;
        }
        // A failed single-Act clause stops before generating the next Act.
        // Aggregate Scope 0 clauses retain their one final sum comparison.
        for(uint property=0u;property<propertyCount;property++){
            uint clause=propertyBase+property*4u;
            if(configWords[clause]!=(1u<<act))continue;
            uint metric=configWords[clause+1u];
            int value=propertyValues[act*9u+metric],threshold=int(configWords[clause+3u]);
            if(configWords[clause+2u]!=0u?value<threshold:value>threshold)return;
        }
    }
    for(uint property=0u;property<propertyCount;property++){
        uint clause=propertyBase+property*4u,acts=configWords[clause],metric=configWords[clause+1u];
        if((acts&(acts-1u))==0u)continue;
        int value=0;
        while(acts!=0u){uint act=uint(findLSB(acts));acts&=acts-1u;value+=propertyValues[act*9u+metric];}
        int threshold=int(configWords[clause+3u]);
        if(configWords[clause+2u]!=0u?value<threshold:value>threshold)return;
    }
    atomicOr(results[i>>5u],1u<<(i&31u));
}
