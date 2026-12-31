// Exercise immutable shader lifetime, including cases where the game drops its
// reference but a device slot or a state block can still hand it back.
static void testProgramIdentity(Bench& b){
    auto d=b.dev.Get();
    auto vs=compile("float4 main(float2 p:POSITION):POSITION{return float4(p,0,1);}","vs_3_0");
    auto ps=compile("float4 main():COLOR0{return float4(1,0,0,1);}","ps_3_0");
    auto other=compile("float4 main():COLOR0{return float4(0,1,0,1);}","ps_3_0");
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
    puts("PASS SM3 bytecode, simultaneous objects, active bindings and captured state");
}
