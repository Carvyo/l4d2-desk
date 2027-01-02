// Exercise immutable shader lifetime, including cases where the game drops its
// reference but a device slot or a state block can still hand it back.
static void testProgramIdentity(Bench& b,bool sm2=false){
    auto d=b.dev.Get();
    auto vs=compile("float4 main(float2 p:POSITION):POSITION{return float4(p,0,1);}",sm2?"vs_2_0":"vs_3_0");
    auto ps=compile("float4 main():COLOR0{return float4(1,0,0,1);}",sm2?"ps_2_0":"ps_3_0");
    auto other=compile("float4 main():COLOR0{return float4(0,1,0,1);}",sm2?"ps_2_0":"ps_3_0");
    using Vertex=ComPtr<IDirect3DVertexShader9>;
    using Pixel=ComPtr<IDirect3DPixelShader9>;
    const auto bytes=[](ID3DBlob* code){return static_cast<DWORD*>(code->GetBufferPointer());};
    auto vertex=[&](){
        Vertex v;TRY(d->CreateVertexShader(bytes(vs.Get()),&v));VERIFY(v);return v;
    };
    auto pixel=[&](ID3DBlob* code){
        Pixel p;TRY(d->CreatePixelShader(bytes(code),&p));VERIFY(p);return p;
    };
    auto exact=[](auto* shader,ID3DBlob* input){
        VERIFY(shader);
        UINT n=0;TRY(shader->GetFunction(nullptr,&n));
        VERIFY(n==input->GetBufferSize());
        std::vector<Byte> code(n+1,0x8f);
        TRY(shader->GetFunction(code.data(),&n));
        VERIFY(n==input->GetBufferSize()&&!memcmp(code.data(),input->GetBufferPointer(),n)&&code[n]==0x8f);
    };
    auto unbind=[&](){TRY(d->SetVertexShader(nullptr));TRY(d->SetPixelShader(nullptr));};
    unbind();
    auto before=b.sync();
    for(U pass=0;pass<4;++pass){
        auto v=vertex(),w=vertex();
        auto x=pixel(ps.Get()),y=pixel(ps.Get()),z=pixel(other.Get());
        VERIFY(v.Get()!=w.Get()&&x.Get()!=y.Get()&&x.Get()!=z.Get());
        TRY(d->SetVertexShader(v.Get()));TRY(d->SetPixelShader(y.Get()));
        Vertex cv;Pixel cp;
        TRY(d->GetVertexShader(&cv));TRY(d->GetPixelShader(&cp));
        VERIFY(cv.Get()==v.Get()&&cp.Get()==y.Get());
        exact(w.Get(),vs.Get());exact(x.Get(),ps.Get());exact(z.Get(),other.Get());
        unbind();
    }
    {
        auto v=vertex();auto p=pixel(ps.Get());
        TRY(d->SetVertexShader(v.Get()));TRY(d->SetPixelShader(p.Get()));
        p.Reset();v.Reset();
        auto w=vertex();auto q=pixel(ps.Get());
        Vertex cv;Pixel cp;
        TRY(d->GetVertexShader(&cv));TRY(d->GetPixelShader(&cp));
        VERIFY(cv.Get()!=w.Get()&&cp.Get()!=q.Get());
        exact(cv.Get(),vs.Get());exact(cp.Get(),ps.Get());unbind();
    }
    {
        auto v=vertex();auto p=pixel(ps.Get());
        ComPtr<IDirect3DStateBlock9> state;
        TRY(d->BeginStateBlock());
        TRY(d->SetVertexShader(v.Get()));TRY(d->SetPixelShader(p.Get()));
        TRY(d->EndStateBlock(&state));
        unbind();p.Reset();v.Reset();
        auto w=vertex();auto q=pixel(ps.Get());
        TRY(state->Apply());
        Vertex cv;Pixel cp;
        TRY(d->GetVertexShader(&cv));TRY(d->GetPixelShader(&cp));
        VERIFY(cv.Get()!=w.Get()&&cp.Get()!=q.Get());
        exact(cv.Get(),vs.Get());exact(cp.Get(),ps.Get());unbind();
    }
    auto after=b.sync();
    VERIFY(before.live==after.live&&before.failed==after.failed&&before.mapped==after.mapped);
    printf("PASS SM%u bytecode, simultaneous objects, active bindings and captured state\n",sm2?2u:3u);
}

// Redeem a previously bound program after the short queue expires, then
// exceed the bound queue capacity without aliasing any live object.
static void testMapLifetime(Bench& b){
    auto d=b.dev.Get();
    auto v=compile("float4 main(float2 p:POSITION):POSITION{return float4(p,.125,1);}","vs_2_0");
    auto u=compile("float4 main(float2 p:POSITION):POSITION{return float4(p,.25,1);}","vs_3_0");
    auto fn=compile("float4 main():COLOR0{return float4(.25,.5,.75,1);}","ps_2_0");
    auto other=compile("float4 main():COLOR0{return float4(.5,.5,.75,1);}","ps_3_0");
    using Vertex=ComPtr<IDirect3DVertexShader9>;
    using Pixel=ComPtr<IDirect3DPixelShader9>;
    auto code=[](ID3DBlob* blob){return static_cast<const DWORD*>(blob->GetBufferPointer());};
    auto check=[](auto* p,ID3DBlob* src){
        U size=0;TRY(p->GetFunction(nullptr,&size));VERIFY(size==src->GetBufferSize());
        std::vector<Byte> data(size,0);
        TRY(p->GetFunction(data.data(),&size));
        VERIFY(!memcmp(data.data(),src->GetBufferPointer(),size));
    };
    const auto before=b.sync();
    auto touch=[&](ID3DBlob* vx,ID3DBlob* px){
        Vertex x,y;Pixel a,z;
        TRY(d->CreateVertexShader(code(vx),&x));TRY(d->CreateVertexShader(code(vx),&y));
        TRY(d->CreatePixelShader(code(px),&a));TRY(d->CreatePixelShader(code(px),&z));
        VERIFY(x.Get()!=y.Get()&&a.Get()!=z.Get());check(x.Get(),vx);check(z.Get(),px);
        TRY(d->SetVertexShader(x.Get()));TRY(d->SetPixelShader(z.Get()));
        TRY(d->SetVertexShader(nullptr));TRY(d->SetPixelShader(nullptr));
    };
    touch(v.Get(),fn.Get());touch(u.Get(),other.Get());
    TRY(d->EvictManagedResources());
    for(int i=0;i<275;++i)TRY(d->Present(nullptr,nullptr,nullptr,nullptr));
    touch(v.Get(),fn.Get());touch(u.Get(),other.Get());
    std::vector<Vertex> more(270);
    for(auto& item:more){
        TRY(d->CreateVertexShader(code(v.Get()),&item));TRY(d->SetVertexShader(item.Get()));
    }
    TRY(d->SetVertexShader(nullptr));
    more.clear();touch(v.Get(),fn.Get());
    // Expiry is bounded per successful Present. Allow the last entries
    // enough presents to drain, then check fresh creations on the same device.
    for(int i=0;i<3625;++i)TRY(d->Present(nullptr,nullptr,nullptr,nullptr));
    touch(v.Get(),fn.Get());touch(u.Get(),other.Get());
    auto after=b.sync();
    VERIFY(after.live==before.live&&after.failed==before.failed&&after.mapped==before.mapped);
    puts("PASS 275-frame reuse, 270 independently bound programs and 3625-frame expiry");
}
