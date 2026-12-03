/* Synthetic ECU bench only. No FDCAN or vehicle output. */
#include "bear_cdc_bench.h"
#include <stdio.h>
#include <string.h>
#include <ctype.h>
static char line[8301];
static size_t used;
static int dropping;
void bear_cdc_reset(void) { used=0; dropping=0; }
static void answer(const char *tag, const char *body, bear_cdc_emit_fn emit)
{
    char out[256];
    int n=snprintf(out,sizeof out,"BEAR1 %s %s\n",tag,body);
    if(n>0 && (size_t)n<sizeof out) emit(out,(size_t)n);
}
static void handle(bear_cdc_emit_fn emit)
{
    char tag[33]={0}; int offset=0;
    if(sscanf(line,"BEAR1 %32[0-9a-f] %n",tag,&offset)!=1 || strlen(tag)!=32 || offset!=39) return;
    const char *cmd=line+offset;
    if(strcmp(cmd,"HELLO")==0) { answer(tag,"HELLO STM32H523 BEAR1 BENCH",emit); return; }
    unsigned channel,baud,bits,tx,rx,timeout; int pos=0;
    if(sscanf(cmd,"UDS %u %u %u %x %x %u %n",&channel,&baud,&bits,&tx,&rx,&timeout,&pos)!=6 || pos==0) {answer(tag,"ERR syntax",emit);return;}
    const char *p=cmd+pos; size_t n=strlen(p);
    if(channel!=1 || baud!=500000 || (bits!=11 && bits!=29) || timeout<100 || timeout>10000 || n<2 || n>8190 || n%2) {answer(tag,"ERR config",emit);return;}
    for(size_t i=0;i<n;i++) if(!isxdigit((unsigned char)p[i])) {answer(tag,"ERR hex",emit);return;}
    if(!((bits==11 && tx==0x7e0 && rx==0x7e8) || (bits==29 && tx==0x18da10f1 && rx==0x18daf110))) {answer(tag,"TIMEOUT",emit);return;}
    if(strcmp(p,"22F190")==0) answer(tag,"RX 62F1905744423930373030303030303030303030",emit);
    else if(strcmp(p,"3E00")==0) answer(tag,"RX 7E00",emit);
    else if(strcmp(p,"1902FF")==0) answer(tag,"RX 5902FF",emit);
    else if(strcmp(p,"1901FF")==0) answer(tag,"RX 5901FF000000",emit);
    else if(strcmp(p,"0100")==0) answer(tag,"RX 410008180000",emit);
    else if(strcmp(p,"0105")==0) answer(tag,"RX 410550",emit);
    else if(strcmp(p,"010C")==0) answer(tag,"RX 410C0000",emit);
    else if(strcmp(p,"010D")==0) answer(tag,"RX 410D00",emit);
    else answer(tag,"TIMEOUT",emit);
}
void bear_cdc_feed(const uint8_t *data,size_t len,bear_cdc_emit_fn emit)
{
    for(size_t i=0;i<len;i++) {
        unsigned b=data[i];
        if(b=='\n') {if(!dropping && used) {line[used]=0;handle(emit);}bear_cdc_reset();}
        else if(b=='\r') continue;
        else if(!dropping) {if(b<32 || b>126 || used>=sizeof line-1) dropping=1; else line[used++]=(char)b;}
    }
}
