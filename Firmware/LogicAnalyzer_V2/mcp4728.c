/** @file mcp4728.c
 *  @brief
 *
 *  @author turchenkov@gmail.com
 *  @bug
 *  @date 2026-03-08
 */
/*! file mcp4728.c
 * Copyright (c) 2026-03-08 turchenkov@gmail.com
 * Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
 * associated documentation files (the "Software"), to deal in the Software without restriction,
 * including without limitation the rights to use, copy, modify, merge, publish, distribute,
 * sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
 * furnished to do so, subject to the following conditions:
 *
 * The above copyright notice and this permission notice shall be included in all copies or
 * substantial portions of the Software.
 *
 * THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED,
 * INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR
 * PURPOSE AND NONINFRINGEMENT.
 * IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR
 * OTHER LIABILITY,  WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR
 * IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
*/

#include "hardware/i2c.h"

#include "mcp4728.h"
#include <assert.h>
#include <strings.h>

#define BUF_CAP (32U)

typedef struct DACInputData {
    MCP4728_VREF     vref;
    MCP4728_PWR_DOWN pd;
    MCP4728_GAIN     gain;
    uint16_t         data;
} DACInputData;

static DACInputData reg_[4];
static DACInputData eep_[4];
static DACInputData read_reg_[4];
static DACInputData read_eep_[4];

typedef struct buf {
    size_t  wr_pos;
    size_t  rd_pos;
    size_t  cap;
    uint8_t data[BUF_CAP];
} lin_buffer_t;

/* */
static void lin_buffer_clr(lin_buffer_t *buf)
{
    buf->rd_pos = 0U;
    buf->wr_pos = 0U;
}

/* */
static bool lin_buffer_put(lin_buffer_t *buf, const uint8_t src)
{
    if (buf->wr_pos == buf->cap) {
        return false;
    }
    buf->data[buf->wr_pos] = src;
    buf->wr_pos++;
    return true;
}

/* */
static bool lin_buffer_get(lin_buffer_t *buf, uint8_t *dst)
{
    if (buf->rd_pos == buf->wr_pos || buf->wr_pos == 0) {
        return false;
    }
    *dst = buf->data[buf->rd_pos];
    buf->rd_pos++;
    return true;
}

struct Wire_t;
typedef struct Wire_t {
    bool (*write)(struct Wire_t *w, uint8_t src);
    bool (*read)(struct Wire_t *w, uint8_t *dst);
    void (*beginTransmission)(struct Wire_t *w);
    size_t (*endTransmission)(struct Wire_t *w);
    size_t (*requestFrom)(struct Wire_t *w, size_t nb);

    //
    uint8_t      addr;
    lin_buffer_t read_buffer;
    lin_buffer_t write_buffer;

} Wire_t;

/**/
static Wire_t wire;

static void wire_bt(Wire_t *w)
{
    lin_buffer_clr(&w->read_buffer);
    lin_buffer_clr(&w->write_buffer);
}

static bool wire_wr(Wire_t *w, uint8_t src)
{
    return lin_buffer_put(&(w->write_buffer), src);
}

static bool wire_rd(Wire_t *w, uint8_t *dst)
{
    return lin_buffer_get(&(w->read_buffer), dst);
}

static size_t wire_rf(Wire_t *w, size_t nb)
{
    int r = i2c_read_blocking(i2c1, w->addr, &(w->read_buffer.data[0]), nb, false);
    if (r > 0) {
        w->read_buffer.wr_pos = (size_t)r;
        return (size_t)r;
    }
    return 0;
}

static size_t wire_et(Wire_t *w)
{
    if (w->write_buffer.wr_pos == 0U) {
        return 0;
    }

    int r = i2c_write_blocking(i2c1, w->addr, &(w->write_buffer.data[0]), w->write_buffer.wr_pos,
                               false);
    if (r < 0) {
        return 0;
    }

    return (size_t)r;
}

/**/
Wire_t *newWire(uint8_t addr)
{
    wire.addr              = addr;
    wire.beginTransmission = &wire_bt;
    wire.endTransmission   = &wire_et;
    wire.read              = wire_rd;
    wire.write             = &wire_wr;
    wire.requestFrom       = &wire_rf;

    wire.read_buffer.cap  = BUF_CAP;
    wire.write_buffer.cap = BUF_CAP;
    lin_buffer_clr(&wire.read_buffer);
    lin_buffer_clr(&wire.write_buffer);

    return &wire;
}

/**************************************************************************************************/

Wire_t *wire_ = NULL;

/* */
static inline uint8_t highByte(const uint16_t w)
{
    return (uint8_t)(w >> 8);
}

/* */
static inline uint8_t lowByte(const uint16_t w)
{
    return (uint8_t)(w);
}

/* */
static uint8_t bitWrite(uint8_t d, const size_t n, const bool val)
{
    assert(n < 8U);
    if (val) {
        d |= (1U << n);
    } else {
        d &= (uint8_t) ~(1U << n);
    }
    return d;
}

/* */
static uint8_t fastWrite(void)
{
    wire_->beginTransmission(wire_);
    for (uint8_t i = 0; i < 4; ++i) {
        wire_->write(wire_, (uint8_t)FAST_WRITE | highByte(reg_[i].data));
        wire_->write(wire_, lowByte(reg_[i].data));
    }
    return wire_->endTransmission(wire_);
}

/* */
static size_t multiWrite(void)
{
    wire_->beginTransmission(wire_);
    for (uint8_t i = 0; i < 4U; ++i) {
        wire_->write(wire_, (uint8_t)MULTI_WRITE | (i << 1U));
        wire_->write(wire_, ((uint8_t)reg_[i].vref << 7U) | ((uint8_t)reg_[i].pd << 5U) |
                                    ((uint8_t)reg_[i].gain << 4U) | highByte(reg_[i].data));
        wire_->write(wire_, lowByte(reg_[i].data));
    }
    return wire_->endTransmission(wire_);
}

/* */
static size_t seqWrite(void)
{
    wire_->beginTransmission(wire_);
    wire_->write(wire_, (uint8_t)SEQ_WRITE);
    for (uint8_t i = 0; i < 4; ++i) {
        wire_->write(wire_, ((uint8_t)eep_[i].vref << 7U) | ((uint8_t)eep_[i].pd << 5U) |
                                    ((uint8_t)eep_[i].gain << 4U) | highByte(eep_[i].data));
        wire_->write(wire_, lowByte(eep_[i].data));
    }
    return wire_->endTransmission(wire_);
}

/* */
static size_t singleWrite(uint8_t ch)
{
    wire_->beginTransmission(wire_);
    wire_->write(wire_, (uint8_t)SINGLE_WRITE | (ch << 1));
    wire_->write(wire_, ((uint8_t)eep_[ch].vref << 7) | ((uint8_t)eep_[ch].pd << 5) |
                                ((uint8_t)eep_[ch].gain << 4) | highByte(eep_[ch].data));
    wire_->write(wire_, lowByte(eep_[ch].data));
    return wire_->endTransmission(wire_);
}

/*----------------------------- public functions ---------------------------------*/

/* */
uint8_t getVref_ch(uint8_t ch)
{
    return (uint8_t)read_reg_[ch].vref;
}

/* */
uint8_t getVref_eep(uint8_t ch)
{
    return (uint8_t)read_eep_[ch].vref;
}

/* */
uint8_t getGain_eep(uint8_t ch)
{
    return (uint8_t)read_eep_[ch].gain;
}

/* */
uint8_t getGain_ch(uint8_t ch)
{
    return (uint8_t)read_reg_[ch].gain;
}

/* */
uint8_t getPowerDown_eep(uint8_t ch)
{
    return (uint8_t)read_eep_[ch].pd;
}

/* */
uint8_t getPowerDown_ch(uint8_t ch)
{
    return (uint8_t)read_reg_[ch].pd;
}

/* */
uint16_t getDACData_eep(uint8_t ch)
{
    return (uint16_t)read_eep_[ch].data;
}

/* */
uint16_t getDACData_ch(uint8_t ch)
{
    return (uint16_t)read_reg_[ch].data;
}

/* */
void readRegisters(void)
{
    wire_->beginTransmission(wire_);
    if (wire_->requestFrom(wire_, 24U) != 24U) {
        return;
    }

    explicit_bzero(&read_eep_, sizeof(read_eep_));
    explicit_bzero(&read_reg_, sizeof(read_reg_));

    for (uint8_t i = 0; i < 8U; ++i) {
        uint8_t data[3];
        bool    isEeprom = i % 2U;

        for (uint8_t j = 0; j < 3U; ++j) {
            if (!wire_->read(wire_, &data[j])) {
                return;
            }
        }

        uint8_t ch = (data[0] & 0x30) >> 4;
        if (isEeprom) {
            read_eep_[ch].vref = (MCP4728_VREF)((data[1] & 0b10000000) >> 7);
            read_eep_[ch].pd   = (MCP4728_PWR_DOWN)((data[1] & 0b01100000) >> 5);
            read_eep_[ch].gain = (MCP4728_GAIN)((data[1] & 0b00010000) >> 4);
            read_eep_[ch].data = (uint16_t)((data[1] & 0b00001111) << 8 | data[2]);
        } else {
            read_reg_[ch].vref = (MCP4728_VREF)((data[1] & 0b10000000) >> 7);
            read_reg_[ch].pd   = (MCP4728_PWR_DOWN)((data[1] & 0b01100000) >> 5);
            read_reg_[ch].gain = (MCP4728_GAIN)((data[1] & 0b00010000) >> 4);
            read_reg_[ch].data = (uint16_t)((data[1] & 0b00001111) << 8 | data[2]);
        }
    }
    // no need for endTransmission()
}

/* */
size_t selectVref(MCP4728_VREF a, MCP4728_VREF b, MCP4728_VREF c, MCP4728_VREF d)
{
    reg_[0].vref = a;
    reg_[1].vref = b;
    reg_[2].vref = c;
    reg_[3].vref = d;

    uint8_t data = (uint8_t)SELECT_VREF;
    for (uint8_t i = 0U; i < 4U; ++i) {
        data = bitWrite(data, 3U - i, ((uint8_t)reg_[i].vref == INTERNAL_2_048V));
    }
    wire_->beginTransmission(wire_);
    wire_->write(wire_, data);
    return wire.endTransmission(wire_);
}

/* */
size_t selectGain(MCP4728_GAIN a, MCP4728_GAIN b, MCP4728_GAIN c, MCP4728_GAIN d)
{
    reg_[0].gain = a;
    reg_[1].gain = b;
    reg_[2].gain = c;
    reg_[3].gain = d;

    uint8_t data = (uint8_t)SELECT_GAIN;
    for (uint8_t i = 0U; i < 4U; ++i) {
        bitWrite(data, 3U - i, ((uint8_t)reg_[i].gain == X2));
    }
    wire_->beginTransmission(wire_);
    wire_->write(wire_, data);
    return wire.endTransmission(wire_);
}

/* */
size_t selectPowerDown(MCP4728_PWR_DOWN a, MCP4728_PWR_DOWN b, MCP4728_PWR_DOWN c,
                       MCP4728_PWR_DOWN d)
{
    reg_[0].pd = a;
    reg_[1].pd = b;
    reg_[2].pd = c;
    reg_[3].pd = d;

    uint8_t h = ((uint8_t)SELECT_PWRDOWN) | ((uint8_t)a << 2) | (uint8_t)b;
    uint8_t l = 0 | ((uint8_t)c << 6) | ((uint8_t)d << 4);

    wire_->beginTransmission(wire_);
    wire_->write(wire_, h);
    wire_->write(wire_, l);
    return wire.endTransmission(wire_);
}

/* */
uint8_t analogWrite(uint16_t a, uint16_t b, uint16_t c, uint16_t d, bool b_eep)
{
    if (b_eep) {
        reg_[0].data = eep_[0].data = a;
        reg_[1].data = eep_[1].data = b;
        reg_[2].data = eep_[2].data = c;
        reg_[3].data = eep_[3].data = d;
        return seqWrite();
    } else {
        reg_[0].data = a;
        reg_[1].data = b;
        reg_[2].data = c;
        reg_[3].data = d;
        return fastWrite();
    }
}

/************************************** End of the file *******************************************/
